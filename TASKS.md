# TASKS.md — Kế hoạch Triển khai Chi tiết FinDesk (LanAccountingSuite)

> Tài liệu này cụ thể hóa lộ trình 12 tuần trong [PLAN.md](./PLAN.md) thành **6 Phase · 12 Sprint · Chi tiết từng Task** theo mô hình **1 Sprint = 1 Tuần**.

---

## Quy ước & Tổng quan Lộ trình

### Ký hiệu Module (Layer)
* `[Domain]` — `Accounting.Domain`: Entities, Enums, Value Objects, Domain Events, công thức Giá vốn lõi.
* `[Application]` — `Accounting.Application`: Use Cases, DTOs, Validators, `RecalculateCostEngine`, Field-stripping RBAC.
* `[Infra]` — `Accounting.Infrastructure`: EF Core 10 DbContext, PostgreSQL Migrations, Dapper Reports, `pg_dump` Backup Service.
* `[Api]` — `Accounting.Api`: ASP.NET Core .NET 10 Web API, JWT Auth, SignalR Hub, Windows Service Host.
* `[Shell]` — `Accounting.DesktopShell`: C# WPF + WebView2 Host, JS↔C# Bridge, Silent Print, cấu hình LAN.
* `[Web]` — `accounting-web`: React 18 + TypeScript + Vite + Ant Design 5 + Tailwind CSS + TanStack Query + Zustand + Print Templates.
* `[Test]` — `Accounting.Domain.Tests` & `Accounting.Integration.Tests`: Unit test kế toán, Concurrency, Accounting Invariants.
* `[Installer]` — `installer/`: Script Inno Setup (`ServerSetup.exe`, `ClientSetup.exe`), Windows Service, Firewall rule.

### Mức độ ưu tiên
* `P0` — Đường găng (Blocker), phải xong trước để mở khóa các task sau.
* `P1` — Nghiệp vụ cốt lõi bắt buộc đạt DoD của Sprint.
* `P2` — Tối ưu UX, mở rộng nâng cao, tiện ích bổ trợ.

### Bản đồ Phase & Sprint (12 Tuần)

| Phase | Tên Giai đoạn | Thời gian | Sprint | Trọng tâm chính |
| :--- | :--- | :--- | :--- | :--- |
| **Phase 1** | Nền tảng & Khung Hybrid LAN | Tuần 1–2 | Sprint 1 – 2 | Solution Clean Architecture, DB Schema, Auth/RBAC, WPF WebView2 Bridge, SignalR, Layout KiotViet |
| **Phase 2** | Quản lý Danh mục & Sổ quỹ cơ bản | Tuần 3 | Sprint 3 | CRUD Hàng hóa/ĐVT/Nhóm/Đối tác, Tồn & Nợ đầu kỳ, Sổ quỹ cơ bản, Excel Import/Export, Search/Barcode |
| **Phase 3** | Nhập hàng & Động cơ Giá vốn | Tuần 4–5 | Sprint 4 – 5 | Hóa đơn mua vào, phân bổ chi phí, MAC tiến, `RecalculateCostEngine` replay lùi ngày, Hủy/Trả hàng nhập |
| **Phase 4** | Bán hàng & Hệ thống In Kép | Tuần 6–7 | Sprint 6 – 7 | Bán hàng đa tab KiotViet, khóa `FOR UPDATE` đa máy LAN, Dual Print (Giao hàng ẩn giá & Tính tiền), Silent Print |
| **Phase 5** | Công nợ, Sổ quỹ & Báo cáo Quản trị | Tuần 8–10 | Sprint 8 – 10 | Thu/chi nợ gắn hóa đơn & chi phí vận hành, Dapper Báo cáo Công nợ/XNT/Thẻ kho/Lợi nhuận, Dashboard, Xuất Excel |
| **Phase 6** | Đóng gói LAN, Sao lưu & Kiểm thử tải | Tuần 11–12 | Sprint 11 – 12 | Khóa sổ định kỳ, Audit Log, Auto `pg_dump` + Restore 1-click, `ServerSetup`/`ClientSetup`, Load test 5 máy & UAT |

---

## Phase 1: Nền tảng & Khung Hybrid LAN (Tuần 1–2)

> **Mục tiêu Phase (DoD):** Chạy được App Desktop trên máy chủ và kết nối thành công từ ít nhất 1 máy trạm khác trong mạng LAN; xác thực JWT hoạt động; phân quyền ẩn/hiện dữ liệu giá vốn hoạt động đúng từ Backend tới Frontend.

### Sprint 1 (Tuần 1): Solution Architecture, Core Schema & Auth/RBAC

**Mục tiêu Sprint:** Dựng xong khung Solution Clean Architecture, toàn bộ Schema PostgreSQL 16 (EF Core Migration), cơ chế JWT Auth và phân quyền bảo mật cột nhạy cảm ở tầng API.

* **Thiết lập Solution & Quy chuẩn dự án**
  * [x] **P1-S1-01** `[Infra]` `P0` Tạo cấu trúc thư mục và Solution `LanAccountingSuite.sln` gồm 6 project `src/` (`Accounting.Domain`, `Accounting.Application`, `Accounting.Infrastructure`, `Accounting.Api`, `Accounting.DesktopShell`) và 2 project `tests/` (`Accounting.Domain.Tests`, `Accounting.Integration.Tests`), thiết lập Dependency Rule theo Clean Architecture.
  * [x] **P1-S1-02** `[Domain]` `P0` Cấu hình `.editorconfig`, `Directory.Build.props` (.NET 10, Nullable enabled, TreatWarningsAsErrors cho lỗi ép kiểu số thực), quy định helper dùng chung `decimal` với quy tắc làm tròn kế toán (`MidpointRounding.AwayFromZero`).

* **Thiết kế Domain Entities & Core Schema (`PLAN.md` §4)**
  * [x] **P1-S1-03** `[Domain]` `P0` Xây dựng BaseEntity, AuditableEntity (`CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`), `RowVersion` concurrency token và các Enums cốt lõi (`PartnerType`, `InvoiceStatus`, `VoucherType`, `VoucherCategory`, `PaymentMethod`, `InventoryRefType`, `DebtType`, `UserRole`).
  * [x] **P1-S1-04** `[Domain]` `P0` Định nghĩa Entities Nhóm Danh mục & Đối tác: `Category`, `Unit`, `Product` (`Sku`, `Barcode`, `Name`, `NormalizedName`, `UnitId`, `DefaultSalePrice`, `CurrentAvgCost`, `CurrentStock`, `MinStock`, `IsActive`, `RowVersion`), `Partner` (`Code`, `Name`, `NormalizedName`, `PartnerType`, `Phone`, `Address`, `TaxCode`, `CurrentReceivable`, `CurrentPayable`).
  * [x] **P1-S1-05** `[Domain]` `P0` Định nghĩa Entities Chứng từ: `PurchaseInvoice` (`PN-YYYYMM-0001`), `PurchaseInvoiceItem` (`AllocatedCost`, `NetUnitCost`), `SalesInvoice` (`HD-YYYYMM-0001`), `SalesInvoiceItem` (`UnitCostSnapshot`, `TotalLineAmount`), `CashVoucher` (`PT`/`PC`).
  * [x] **P1-S1-06** `[Domain]` `P0` Định nghĩa Entities Sổ cái & Hệ thống: `InventoryTransaction`, `DebtTransaction`, `User`, `Role`, `SystemSetting`, `AuditLog`, `PeriodLock`.
  * [x] **P1-S1-07** `[Infra]` `P0` Cấu hình `AccountingDbContext` (EF Core 10 + Npgsql): ép toàn bộ trường tiền tệ thành `NUMERIC(18, 2)`, số lượng và đơn giá thành `NUMERIC(18, 4)` (tuyệt đối không dùng `float`/`double`), cấu hình Unique Index cho `Sku`, `Barcode`, `Code`, Composite Index cho `(ProductId, TransactionDate, Id)` trên `InventoryTransactions` và `(PartnerId, TransactionDate, Id)` trên `DebtTransactions`.
  * [x] **P1-S1-08** `[Infra]` `P0` Tạo `InitialCreate` Migration cho PostgreSQL 16 và `DbSeeder` dữ liệu khởi tạo (3 Roles mặc định: `Admin`, `Accountant`, `SalesStaff`; tài khoản `admin` mặc định; một số `Units` & `SystemSettings` mặc định như cấu hình chặn xuất âm kho = `true`).

* **Backend API, JWT Auth & Phân quyền dữ liệu nhạy cảm**
  * [x] **P1-S1-09** `[Api]` `P0` Cấu hình `Accounting.Api` (.NET 10): Global Exception Handling (ProblemDetails), Serilog ghi file log theo ngày, Swagger/OpenAPI (môi trường Dev), CORS mở linh hoạt cho IP/origin trong dải LAN.
  * [x] **P1-S1-10** `[Application]` `P0` Cài đặt Auth Service: băm mật khẩu bằng `Argon2id` (hoặc `BCrypt`), phát hành JWT Access Token + Refresh Token, endpoint `/api/auth/login`, `/api/auth/refresh`, `/api/auth/me`.
  * [x] **P1-S1-11** `[Api]` `P0` Xây dựng RBAC & Endpoint CRUD User/Role/SystemSettings cơ bản (`Admin` toàn quyền, `Accountant` xem vốn/lãi & khóa sổ, `SalesStaff` bán hàng/kho).
  * [x] **P1-S1-12** `[Application]` `P0` Thiết kế cơ chế **Backend DTO Field Stripping / Role-based Projection** (không chỉ ẩn ở UI): đảm bảo mọi DTO/Response trả về cho `SalesStaff` không chứa `CurrentAvgCost`, `UnitCostSnapshot`, `NetUnitCost`, `Profit`.
  * [x] **P1-S1-13** `[Test]` `P1` Viết Integration Test kiểm tra Migration chạy sạch trên PostgreSQL test DB, login JWT thành công và test verify JSON response của `SalesStaff` hoàn toàn không có trường giá vốn/lợi nhuận.

**Definition of Done (Sprint 1):**
* Build `LanAccountingSuite.sln` 0 errors, `dotnet ef database update` tạo đủ 16+ bảng trên PostgreSQL 16 với đúng kiểu `NUMERIC(18,2)` / `NUMERIC(18,4)`.
* API login JWT và test phân quyền field-stripping pass 100%.

---

### Sprint 2 (Tuần 2): WPF WebView2 DesktopShell, JS↔C# Bridge, SignalR & Layout KiotViet

**Mục tiêu Sprint:** Chạy được Desktop App (`.exe`) nhúng React SPA qua WebView2, kết nối JS↔C# Bridge, cập nhật trạng thái LAN qua SignalR và hoàn thiện khung giao diện chuẩn KiotViet.

* **Khởi tạo Frontend SPA (`accounting-web`)**
  * [x] **P1-S2-01** `[Web]` `P0` Khởi tạo `accounting-web` với React 18 + TypeScript + Vite + Ant Design 5 + Tailwind CSS (cấu hình locale `vi_VN`, theme màu chủ đạo `#0070F4`, hover `#0052CC`, nền `#F4F6F8`, cấu hình tương thích giữa Tailwind và Ant Design 5).
  * [x] **P1-S2-01b** `[Web]` `P0` Xây dựng bộ helper & component **định dạng tiền tệ Việt Nam**: `formatVnd()` dùng `Intl.NumberFormat('vi-VN')` (dấu chấm phân cách hàng nghìn, không hiện `.00` thừa, VD: `1.250.000 ₫` hoặc `1.250.000`), `formatQty()` cho số lượng, và component `CurrencyInput` (Ant Design `InputNumber` tự format dấu `.` khi gõ và parse chuẩn về `number`/`decimal`).
  * [x] **P1-S2-02** `[Web]` `P0` Cấu hình Axios client (dynamic `baseURL` lấy từ DesktopShell Bridge hoặc `.env` khi chạy web, interceptor đính kèm JWT & auto refresh token), TanStack Query client và Zustand store (`useAuthStore`, `useAppConfigStore`, `useLanStatusStore`).
  * [x] **P1-S2-03** `[Web]` `P0` Xây dựng màn hình Đăng nhập & Route Guard theo Role (`Admin`, `Accountant`, `SalesStaff`), cơ chế ẩn các tab/cột nhạy cảm tương ứng với dữ liệu Backend trả về.

* **Desktop Shell (`Accounting.DesktopShell`) & Cầu nối JS ↔ C#**
  * [x] **P1-S2-04** `[Shell]` `P0` Tạo project WPF (.NET 10) tích hợp `Microsoft.WebView2`, cấu hình `appsettings.json` / local config lưu `Mode` (`Server` hoặc `Client`) và `ServerUrl` (VD: `http://192.168.1.100:5000`).
  * [x] **P1-S2-05** `[Shell]` `P0` Xây dựng màn hình cấu hình **LAN Config Dialog** (WPF native) khi khởi động lần đầu ở chế độ Client hoặc khi mất kết nối: nhập IP/Port Server, nút "Kiểm tra kết nối" (`/api/health`), lưu cấu hình cục bộ theo máy trạm.
  * [x] **P1-S2-06** `[Shell]` `P0` Xây dựng `HostBridge` (C# `HostObject` / `WebMessageReceived` <-> `window.chrome.webview` phía JS) hỗ trợ các lệnh nền tảng: `getAppConfig()`, `saveServerUrl(url)`, `getInstalledPrinters()`, `getMachineName()`.
  * [x] **P1-S2-07** `[Web]` `P1` Xây dựng `src/bridge/desktopBridge.ts` bọc giao tiếp với `window.chrome.webview` kèm fallback an toàn khi mở app trên trình duyệt Chrome/Edge thường trong mạng LAN.

* **SignalR LAN Sync & Khung Giao diện KiotViet (`PLAN.md` §5)**
  * [x] **P1-S2-08** `[Api]` `P1` Cấu hình SignalR Hub (`LanSyncHub` tại `/hubs/lan-sync`) xác thực qua JWT query token, quản lý danh sách máy trạm đang online (`MachineName`, `UserName`).
  * [x] **P1-S2-09** `[Web]` `P1` Xây dựng `signalrClient.ts` tự động reconnect và cập nhật chấm trạng thái trên Top Bar (`LAN Online — <ServerIP>` màu xanh / `Mất kết nối` màu đỏ).
  * [x] **P1-S2-10** `[Web]` `P0` Xây dựng **Layout 2 tầng chuẩn KiotViet** (mang tên thương hiệu **FinDesk** trên tiêu đề cửa sổ, màn hình đăng nhập & Top Bar):
    * Tầng trên (mỏng): Tên doanh nghiệp, chấm xanh `LAN Online — <IP>`, nút chuyển nhanh **Màn hình Bán hàng**, thông báo, menu Tài khoản / Cấu hình máy trạm.
    * Tầng chính (xanh dương `#0070F4`): `Tổng quan` · `Hàng hóa` · `Giao dịch` (Nhập hàng / Hóa đơn / Trả hàng) · `Đối tác` (Khách hàng / NCC) · `Sổ quỹ` · `Báo cáo` · `Thiết lập`.
  * [x] **P1-S2-11** `[Web]` `P1` Xây dựng bộ Layout Component dùng chung cho các trang quản lý: `LeftFilterSidebar` (rộng `240px`), `TableToolbar` (Thêm mới, Xuất Excel, Chọn cột hiển thị), `CompactDataTable` (mật độ cao, hỗ trợ Expandable Row, số tiền căn phải font `tabular-nums` đậm).
  * [x] **P1-S2-12** `[Test]` `P1` Kiểm thử chạy thử `Accounting.Api` trên máy Server và kết nối từ 1 máy Client qua IP LAN (verify API, SignalR Online dot, đăng nhập bằng 2 role khác nhau).

**Definition of Done (Sprint 2 / Phase 1):**
* Mở `Accounting.DesktopShell.exe` trên máy chủ và máy trạm LAN, kết nối thành công qua IP tĩnh LAN.
* SignalR hiển thị `LAN Online` ổn định; chuyển tab mượt; Role `SalesStaff` không thấy bất kỳ dữ liệu giá vốn nào ở cả UI lẫn API payload.

---

## Phase 2: Quản lý Danh mục & Sổ quỹ cơ bản (Tuần 3)

> **Mục tiêu Phase (DoD):** Quản lý đầy đủ Hàng hóa, Nhóm hàng, ĐVT, Khách hàng, Nhà cung cấp, Sổ quỹ thu/chi cơ bản và Tồn/Nợ đầu kỳ; nhập được 1.000 mã hàng từ Excel trong dưới 3 giây; tìm kiếm không dấu và quét barcode phản hồi dưới 150ms.

### Sprint 3 (Tuần 3): CRUD Danh mục, Tồn/Nợ đầu kỳ, Tìm kiếm nhanh & Excel Import/Export

* **Backend Danh mục, Đối tác & Khởi tạo đầu kỳ**
  * [x] **P2-S3-01** `[Application]` `P0` Xây dựng CRUD API & FluentValidation cho `Categories` (hỗ trợ cây nhóm hàng 2–3 cấp), `Units` (Đơn vị tính).
  * [x] **P2-S3-02** `[Application]` `P0` Xây dựng CRUD API cho `Products`: tự sinh `Sku` nếu bỏ trống, kiểm tra trùng `Sku`/`Barcode`, tự sinh `NormalizedName` (chuyển tiếng Việt không dấu viết thường), hỗ trợ soft-delete (`IsActive = false`) khi hàng hóa đã phát sinh giao dịch.
  * [x] **P2-S3-03** `[Application]` `P0` Xây dựng Endpoint tìm kiếm nhanh hàng hóa (`GET /api/products/quick-search?q=...`) tối ưu truy vấn theo prefix `Sku`, khớp chính xác `Barcode`, và tìm `NormalizedName` (sử dụng PostgreSQL `pg_trgm` / B-Tree index để đạt `< 150ms`).
  * [x] **P2-S3-04** `[Application]` `P0` Xây dựng CRUD API cho `Partners` (Khách hàng / Nhà cung cấp / Cả hai), tự sinh mã `KH-0001` / `NCC-0001`, kiểm tra trùng SĐT hoặc Mã đối tác.
  * [x] **P2-S3-05** `[Application]` `P1` Xây dựng Use Case **Nhập Tồn đầu kỳ & Giá vốn đầu kỳ** cho sản phẩm (ghi bản ghi `Adjustment` vào `InventoryTransactions`, cập nhật `CurrentStock` & `CurrentAvgCost`) và **Nhập Công nợ đầu kỳ** cho đối tác (ghi `DebtTransactions`, cập nhật `CurrentReceivable` / `CurrentPayable`).
  * [x] **P2-S3-06** `[Application]` `P1` Xây dựng API Sổ quỹ cơ bản (`CashVouchers`): tạo, xem danh sách, lọc, hủy phiếu thu/chi độc lập (`PT-YYYYMM-0001` / `PC-YYYYMM-0001`) theo phương thức `Cash` / `BankTransfer`.

* **Excel Import / Export tốc độ cao (ClosedXML)**
  * [x] **P2-S3-07** `[Infra]` `P0` Xây dựng `ExcelImportService` (ClosedXML) đọc file `.xlsx` mẫu danh mục Hàng hóa (tự động tạo `Category` / `Unit` mới nếu chưa có, validate kiểu số `decimal`, báo lỗi chi tiết theo từng dòng).
  * [x] **P2-S3-08** `[Infra]` `P0` Tối ưu batch insert PostgreSQL (EF Core batch / `NpgsqlBinaryImporter` hoặc bulk insert trong Transaction) để import **1.000 mã hàng + tồn đầu kỳ dưới 3 giây**; hỗ trợ xuất file Excel mẫu và xuất danh sách Hàng hóa / Đối tác.

* **Frontend Danh mục, Sổ quỹ cơ bản & Kiểm thử hiệu năng**
  * [x] **P2-S3-09** `[Web]` `P0` Xây dựng màn hình **Hàng hóa** phong cách KiotViet: bộ lọc trái 240px (Nhóm hàng, Tồn kho: Còn hàng / Hết hàng / Dưới định mức, Trạng thái), bảng Compact hỗ trợ Expandable Row xem tồn/giá vốn (theo role)/thông số, Modal Thêm/Sửa & Modal Import Excel 3 bước (Tải mẫu -> Upload & Preview lỗi -> Xác nhận).
  * [x] **P2-S3-10** `[Web]` `P0` Xây dựng màn hình **Đối tác** (2 tab hoặc bộ lọc Khách hàng / Nhà cung cấp): hiển thị Nợ cần thu / Nợ cần trả, Modal Thêm/Sửa, nhập công nợ đầu kỳ, Export Excel.
  * [x] **P2-S3-11** `[Web]` `P1` Xây dựng màn hình **Sổ quỹ cơ bản**: bảng phiếu thu/chi, lọc theo khoảng thời gian, loại phiếu, phương thức thanh toán, Modal lập Phiếu thu / Phiếu chi nhanh.
  * [x] **P2-S3-12** `[Test]` `P1` Viết benchmark test đo hiệu năng import 1.000 mã hàng (`< 3s`) và benchmark query tìm kiếm không dấu / barcode trên tập 10.000 mã hàng (`< 150ms`).

**Definition of Done (Sprint 3 / Phase 2):**
* Quản trị đầy đủ Hàng hóa, Nhóm hàng, ĐVT, Khách hàng, Nhà cung cấp, Sổ quỹ cơ bản và nhập Tồn/Nợ đầu kỳ.
* Benchmark đạt: Import 1.000 mã hàng `< 3s`; Search không dấu & Barcode `< 150ms`.

---

## Phase 3: Nhập hàng & Động cơ Giá vốn (Tuần 4–5)

> **Mục tiêu Phase (DoD):** Lập và hủy hóa đơn nhập hàng có phân bổ chi phí mua hàng; cài đặt hoàn chỉnh **Giá vốn bình quân gia quyền di động (MAC)** và `RecalculateCostEngine`; Pass 100% bộ Unit Test giá vốn khớp tuyệt đối với bảng tính Excel mẫu.

### Sprint 4 (Tuần 4): Hóa đơn Nhập hàng, Phân bổ chi phí & Thuật toán MAC tiến

**Mục tiêu Sprint:** Hoàn thiện luồng nghiệp vụ Mua hàng xuôi theo thời gian (Forward MAC), ghi nhận đồng thời Sổ kho và Sổ công nợ phải trả.

* **Domain & Application — Động cơ MAC tiến**
  * [x] **P3-S4-01** `[Domain]` `P0` Cài đặt `MovingAverageCostCalculator`: tính đơn giá nhập thực tế ($P_{\text{nhập thực tế}} = \text{Đơn giá mua} - \text{Chiết khấu phân bổ} + \text{Chi phí vận chuyển/khác phân bổ}$) và công thức MAC:
    $$\text{Giá vốn mới} = \frac{(Q_{\text{tồn cũ}} \times C_{\text{vốn cũ}}) + (Q_{\text{nhập}} \times P_{\text{nhập thực tế}})}{Q_{\text{tồn cũ}} + Q_{\text{nhập}}}$$
    Xử lý chuẩn các biên: $Q_{\text{tồn cũ}} \le 0$ (giá vốn mới = $P_{\text{nhập thực tế}}$), tồn về $0$ (giữ giá vốn gần nhất để tham chiếu).
  * [x] **P3-S4-02** `[Application]` `P0` Xây dựng thuật toán phân bổ chiết khấu hóa đơn (`Discount`) và chi phí mua hàng (`ExtraCost`) theo tỷ lệ giá trị từng dòng hàng (`AllocatedCost`, `NetUnitCost`), xử lý làm tròn phần dư ở dòng cuối để tổng phân bổ khớp 100%.
  * [x] **P3-S4-03** `[Application]` `P0` Xây dựng Use Case **Lập/Lưu Nháp (`Draft`) & Chốt (`Completed`) Hóa đơn Nhập hàng** (`PN-YYYYMM-0001`):
    * Kiểm tra danh sách mã hàng hợp lệ, khóa dòng sản phẩm bằng `SELECT ... FOR UPDATE` sắp xếp theo `ProductId`.
    * Tạo `InventoryTransactions` (`RefType = Purchase`, `BalanceQtyAfter`, `AvgCostAfter`).
    * Cập nhật `Products.CurrentStock` và `Products.CurrentAvgCost`.
    * Tạo `DebtTransactions` (`Payable`, `+TotalAmount`) và cập nhật `Partners.CurrentPayable`.
    * Nếu `PaidAmount > 0`: tự động sinh `CashVoucher` (`Payment` — `Trả nợ NCC`) và ghi giảm `DebtTransactions` (`-PaidAmount`).

* **API & UI Màn hình Nhập hàng**
  * [x] **P3-S4-04** `[Api]` `P1` Tạo `PurchaseInvoicesController` (List có filter/paging, GetById, CreateDraft, Complete, UpdateDraft), đẩy thông báo SignalR `StockUpdated` khi chốt phiếu nhập.
  * [x] **P3-S4-05** `[Web]` `P0` Xây dựng màn hình **Danh sách Phiếu Nhập hàng**: bộ lọc trái 240px (Thời gian, NCC, Trạng thái `Draft`/`Completed`/`Cancelled`), bảng Compact có Expandable Row hiển thị chi tiết mặt hàng, chi phí phân bổ, lịch sử thanh toán.
  * [x] **P3-S4-06** `[Web]` `P0` Xây dựng màn hình **Tạo/Sửa Phiếu Nhập hàng**: thanh tìm hàng nhanh (SKU/Barcode/tên không dấu), lưới nhập SL + Đơn giá + Chiết khấu dòng, nhập Chi phí mua hàng (`ExtraCost`) và Chiết khấu phiếu ở panel phải với preview `NetUnitCost` tức thì, chọn NCC và số tiền đã trả (`Cash`/`BankTransfer`).
  * [x] **P3-S4-07** `[Test]` `P0` Viết bộ Unit Test trong `Accounting.Domain.Tests` kiểm tra công thức phân bổ chi phí, làm tròn số lẻ `NUMERIC(18,4)` và tính MAC qua nhiều lô nhập liên tiếp.

**Definition of Done (Sprint 4):**
* Tạo và chốt được phiếu nhập hàng có chiết khấu + chi phí vận chuyển; tồn kho, giá vốn `CurrentAvgCost`, sổ kho và công nợ NCC cập nhật chính xác trong 1 transaction.

---

### Sprint 5 (Tuần 5): RecalculateCostEngine, Hủy/Sửa chứng từ quá khứ & Trả hàng nhập

**Mục tiêu Sprint:** Xử lý triệt để các kịch bản thực tế làm thay đổi lịch sử giá vốn (nhập lùi ngày, hủy phiếu nhập cũ, xuất âm bù sau, trả hàng nhập) và đối soát khớp 100% Excel mẫu.

* **Động cơ Tính lại Giá vốn (`RecalculateCostEngine`)**
  * [x] **P3-S5-01** `[Application]` `P0` Xây dựng `RecalculateCostEngine` chạy trong Transaction PostgreSQL khóa theo danh sách `ProductId` (`SELECT ... FOR UPDATE ORDER BY Id`):
    * Nhận đầu vào `(ProductId, FromTransactionDate)`.
    * Xác định số dư đầu mốc (`BalanceQty`, `AvgCost`) ngay trước `FromTransactionDate`.
    * Đọc và phát lại (replay) toàn bộ `InventoryTransactions` hợp lệ theo đúng thứ tự thời gian `(TransactionDate, CreatedAt, Id)` đến hiện tại.
    * Với giao dịch nhập (`Purchase` / `Adjustment` dương): cập nhật lại `AvgCostAfter` theo công thức MAC.
    * Với giao dịch xuất (`Sale` / `CancelPurchase`): cập nhật lại `UnitCost`, `TotalCostChange`, `AvgCostAfter` trên `InventoryTransactions` và đồng bộ ngược `UnitCostSnapshot` trên `SalesInvoiceItems` tương ứng.
    * Cuối chuỗi replay: cập nhật `Products.CurrentStock` và `Products.CurrentAvgCost`.
  * [x] **P3-S5-02** `[Application]` `P0` Tích hợp `RecalculateCostEngine` vào luồng **Nhập hóa đơn mua hàng lùi ngày (Backdated)** (`InvoiceDate < thời điểm giao dịch gần nhất của sản phẩm`).
  * [x] **P3-S5-03** `[Application]` `P0` Xây dựng Use Case **Hủy Hóa đơn Nhập hàng** (`Completed` -> `Cancelled`, bắt buộc nhập `CancelReason`): sinh bút toán đảo `CancelPurchase` trong `InventoryTransactions`, đảo công nợ `DebtTransactions` (và hủy/đảo phiếu chi liên quan nếu cần), sau đó gọi `RecalculateCostEngine` cho các mã hàng bị ảnh hưởng.
  * [x] **P3-S5-04** `[Application]` `P1` Hỗ trợ chế độ cấu hình **Cho phép/Chặn xuất âm kho** (`AllowNegativeStock` trong `SystemSettings`): khi bật cho phép xuất âm, xuất kho tạm tính theo giá vốn gần nhất; ngay khi có phiếu nhập bù sau đó (hoặc nhập lùi ngày), `RecalculateCostEngine` tự động tính lại giá vốn chuẩn cho các lần bán âm trước đó.

* **Trả hàng nhập (Purchase Return) & Kiểm thử đối soát**
  * [x] **P3-S5-05** `[Application]` `P1` Xây dựng Use Case **Trả hàng nhập** (gắn hoặc tham chiếu phiếu nhập gốc, xuất trả kho theo đúng `NetUnitCost` của lô nhập gốc, giảm công nợ phải trả hoặc tạo phiếu thu hoàn tiền NCC, kích hoạt `RecalculateCostEngine` nếu cần) + UI tạo phiếu Trả hàng nhập.
  * [x] **P3-S5-06** `[Web]` `P1` Bổ sung nút **Hủy phiếu nhập** (Modal nhập lý do hủy, cảnh báo rõ ảnh hưởng giá vốn các phiếu bán sau đó) và nút **Trả hàng nhập** trên màn hình chi tiết phiếu nhập.
  * [x] **P3-S5-07** `[Test]` `P0` Xây dựng bộ Test Case đối chiếu bảng tính Excel mẫu (nhiều lô giá khác nhau -> bán xen kẽ -> nhập lùi ngày -> hủy phiếu nhập cũ -> trả hàng nhập -> bán tiếp), verify 100% `CurrentAvgCost`, `UnitCostSnapshot`, `BalanceQtyAfter`, `AvgCostAfter` khớp tuyệt đối đến từng đồng.

**Definition of Done (Sprint 5 / Phase 3):**
* Pass 100% bộ Unit Test và Integration Test của `RecalculateCostEngine` (khớp tuyệt đối với bảng tính Excel mẫu).
* Không có hard-delete hóa đơn đã chốt; mọi thao tác hủy/lùi ngày/trả hàng giữ sổ kho & công nợ cân bằng tuyệt đối.

---

## Phase 4: Bán hàng & Hệ thống In Kép — Dual Print (Tuần 6–7)

> **Mục tiêu Phase (DoD):** Màn hình bán hàng đa tab tốc độ cao chuẩn KiotViet; khóa concurrency đa máy LAN không bán vượt tồn; bấm 1 nút `F9` xuất đồng thời đúng 2 mẫu in độc lập ra 2 máy in đã cấu hình; kiểm chứng **Phiếu giao hàng** không lộ bất kỳ thông tin giá hay công nợ nào.

### Sprint 6 (Tuần 6): Động cơ Bán hàng, Khóa Concurrency LAN & Trả hàng bán

**Mục tiêu Sprint:** Hoàn thiện Backend & Frontend lập hóa đơn bán hàng tốc độ cao, chống Race Condition giữa nhiều máy trạm LAN, đồng bộ tồn kho SignalR tức thời.

* **Backend Bán hàng, Concurrency & Trả hàng bán**
  * [x] **P4-S6-01** `[Application]` `P0` Xây dựng Use Case **Chốt Hóa đơn Bán hàng** (`HD-YYYYMM-0001`):
    * Lock các dòng `Products` theo thứ tự `OrderBy(x => x.ProductId)` bằng `SELECT ... FOR UPDATE` trong Transaction `ReadCommitted` để chống Race Condition và Deadlock khi nhiều máy LAN bán cùng 1 mã hàng.
    * Kiểm tra tồn kho khả dụng (chặn nếu `AllowNegativeStock == false` và `CurrentStock < Quantity`, trả lỗi rõ tên hàng + tồn thực tế).
    * Chụp cứng `UnitCostSnapshot = product.CurrentAvgCost` vào `SalesInvoiceItems` (cố định giá vốn tại thời điểm bán).
    * Ghi `InventoryTransactions` (`Sale`), trừ `Products.CurrentStock`, ghi `DebtTransactions` (`Receivable`, `+TotalAmount`), tự động sinh `CashVoucher` (`Receipt`) nếu `PaidAmount > 0` và cập nhật `Partners.CurrentReceivable`.
    * Hỗ trợ trường hợp bán lùi ngày (gọi `RecalculateCostEngine` để lấy đúng giá vốn tại thời điểm bán quá khứ và replay các giao dịch sau đó).
  * [x] **P4-S6-02** `[Application]` `P1` Xây dựng Use Case **Hủy Hóa đơn Bán hàng** (bắt buộc nhập lý do, sinh `CancelSale` hoàn lại tồn kho theo đúng `UnitCostSnapshot` của hóa đơn bị hủy, đảo `DebtTransactions`, hủy/đảo `CashVoucher` gắn trực tiếp nếu có) + **Khách trả hàng bán** (`SalesReturn`: nhập lại kho theo giá vốn của hóa đơn bán gốc, ghi giảm công nợ hoặc chi tiền hoàn khách).
  * [x] **P4-S6-03** `[Api]` `P0` Tạo `SalesInvoicesController` + `SalesReturnsController`: áp dụng triệt để Backend DTO Field-Stripping (nhân viên bán hàng chỉ nhận `UnitPrice`, `Discount`, `TotalLineAmount`, `OldDebt`, `NewDebt`; tuyệt đối không có `UnitCostSnapshot` hay `Profit`).
  * [x] **P4-S6-04** `[Api]` `P0` Phát sự kiện SignalR `OnStockChanged(List<ProductStockDto>)` và `OnSalesInvoiceCreated` ngay sau khi Transaction Commit thành công tới toàn bộ máy trạm LAN.

* **Frontend Màn hình Bán hàng & Danh sách Hóa đơn phong cách KiotViet**
  * [x] **P4-S6-05** `[Web]` `P0` Xây dựng màn hình **Bán hàng (POS / Invoice Entry)** tối ưu tốc độ:
    * Hỗ trợ **Đa tab đơn hàng song song** (`Đơn 1`, `Đơn 2`, `+ Thêm đơn`) lưu trạng thái tạm trên Zustand để tiếp nhiều khách cùng lúc.
    * Thanh tìm kiếm sản phẩm (`F3`): hỗ trợ gõ tiếng Việt không dấu, mã SKU và nhận chuỗi từ máy quét Barcode (tự động cộng +1 số lượng nếu đã có trong giỏ).
    * **Cột trái (70%):** Giỏ hàng bảng Compact sửa trực tiếp `Số lượng`, `Đơn giá`, `Chiết khấu (VNĐ / %)`, `Ghi chú dòng`, xóa dòng bằng phím tắt.
    * **Cột phải (30%):** Chọn/Thêm nhanh Khách hàng (`F4`), tự động hiển thị **Nợ cũ** (`CurrentReceivable`), Chiết khấu hóa đơn, Địa chỉ giao hàng, Phương thức thanh toán (`Tiền mặt` / `Chuyển khoản`), Tiền khách đưa, tự tính **Tiền thừa** hoặc **Ghi nợ mới** (`Tổng nợ hiện tại`).
  * [x] **P4-S6-06** `[Web]` `P1` Kết nối SignalR listener trên màn hình Bán hàng: tự động cập nhật badge số tồn kho real-time ngay trên kết quả tìm kiếm và cảnh báo nếu hàng trong giỏ bị máy khác bán hết.
  * [x] **P4-S6-07** `[Web]` `P1` Xây dựng màn hình **Danh sách Hóa đơn Bán hàng** (cột lọc trái 240px, bảng Compact có Expandable Row hiển thị chi tiết hàng hóa — ẩn cột giá vốn/lãi với role `SalesStaff`, lịch sử thanh toán, nút Hủy phiếu, Trả hàng và cụm nút In lại).

**Definition of Done (Sprint 6):**
* Hai máy trạm LAN cùng bấm thanh toán 1 mã hàng còn tồn 1 chiếc: 1 máy thành công, 1 máy nhận thông báo hết hàng đúng đắn, tồn kho về `0` (không âm, không deadlock).
* Phím tắt `F3`, `F4`, chuyển tab đơn hàng hoạt động mượt mà; màn hình không giật lag.

---

### Sprint 7 (Tuần 7): Hệ thống In Kép (Dual Print) & C# Silent Print Bridge

**Mục tiêu Sprint:** Triển khai hoàn chỉnh 2 mẫu in HTML/CSS độc lập từ 1 hóa đơn duy nhất, tích hợp C# Silent Print chọn máy in riêng theo từng mẫu trên 3 khổ giấy A4, A5, K80.

* **Thiết kế 2 Mẫu In HTML/CSS (`PLAN.md` §3.3 & §8.4)**
  * [x] **P4-S7-01** `[Web]` `P0` Xây dựng `src/print-templates/DeliveryNoteTemplate.tsx` (**Mẫu 1: Phiếu Giao Hàng**):
    * Hiển thị: Thông tin cửa hàng/doanh nghiệp, Mã phiếu, Ngày giờ, Tên/SĐT/Địa chỉ giao hàng, bảng hàng hóa (`STT`, `Mã hàng`, `Tên hàng`, `ĐVT`, `Số lượng`, `Quy cách/Ghi chú`), tổng số lượng, chữ ký 3 bên (`Người lập – Người giao – Người nhận`).
    * **Ràng buộc bảo mật bắt buộc:** Không truyền và không render bất kỳ trường nào liên quan đến `Đơn giá`, `Chiết khấu`, `Thành tiền`, `Tổng tiền`, `Đã trả`, `Nợ cũ`, `Tổng nợ`.
  * [x] **P4-S7-02** `[Web]` `P0` Xây dựng `src/print-templates/SalesInvoiceTemplate.tsx` (**Mẫu 2: Phiếu Tính Tiền / Hóa Đơn**):
    * Hiển thị: Toàn bộ thông tin hàng hóa + `Đơn giá`, `Chiết khấu`, `Thành tiền`, `Tổng tiền hàng`, `Giảm giá hóa đơn`, `Tổng cộng`, `Khách đã trả`, `Nợ cũ`, `Tổng nợ hiện tại`, hàm đọc **Số tiền bằng chữ tiếng Việt**, và ảnh/SVG **QR Chuyển khoản ngân hàng (VietQR)** động theo số tiền cần thu.
  * [x] **P4-S7-03** `[Web]` `P0` Xây dựng bộ CSS `@media print` & `@page` hỗ trợ linh hoạt 3 khổ giấy: **A4**, **A5 (ngang/dọc)**, và **K80 (máy in nhiệt 80mm)**; cấu hình `thead { display: table-header-group; }`, `tr { break-inside: avoid; }` để hóa đơn dài **> 20 dòng hàng** tự sang trang đẹp, không cắt chữ, không vỡ bảng.

* **C# Silent Print Engine & Cấu hình Máy in Cục bộ**
  * [x] **P4-S7-04** `[Shell]` `P0` Cài đặt **Silent Print Engine** trong `Accounting.DesktopShell` sử dụng WebView2 (`CoreWebView2.PrintAsync` với `CoreWebView2PrintSettings` không hiện dialog) hoặc render cửa sổ ẩn để gửi lệnh in trực tiếp tới `PrinterName` được chỉ định.
  * [x] **P4-S7-05** `[Shell]` `P0` Mở rộng `HostBridge` với hàm `silentPrint(templateType: 'delivery' | 'invoice', htmlContent: string, paperSize: 'A4' | 'A5' | 'K80')`, cơ chế hàng đợi tuần tự (queue) khi gọi `F9` để không bị đè job in khi in liên tiếp 2 mẫu ra 2 máy in.
  * [x] **P4-S7-06** `[Web]` `P1` Xây dựng trang **Thiết lập Máy in & Mẫu in** (lưu cấu hình cục bộ theo từng máy trạm): chọn máy in mặc định + khổ giấy riêng cho **Phiếu Giao Hàng** (VD: Máy in kho A5) và máy in mặc định + khổ giấy riêng cho **Phiếu Tính Tiền** (VD: Máy in quầy A4/K80), cấu hình tài khoản ngân hàng VietQR & thông tin header/footer cửa hàng.
  * [x] **P4-S7-07** `[Web]` `P0` Gắn phím tắt toàn màn hình Bán hàng & Expandable Row:
    * `F9`: Lưu/Chốt hóa đơn & Tự động in **cả 2 mẫu** (`DeliveryNote` -> máy in kho, `SalesInvoice` -> máy in quầy).
    * `Alt + 1`: Chỉ in **Phiếu Giao Hàng**.
    * `Alt + 2`: Chỉ in **Phiếu Tính Tiền**.
    * Fallback mở `window.print()` nếu người dùng chạy bằng trình duyệt ngoài WebView2.
  * [x] **P4-S7-08** `[Test]` `P0` Viết Unit/Component Test kiểm tra output DOM/HTML của `DeliveryNoteTemplate` với dữ liệu hóa đơn có chiết khấu & nợ cũ: khẳng định kết quả render không chứa giá trị đơn giá, thành tiền, tổng tiền hay số nợ; kiểm thử in thực tế (> 20 dòng hàng) trên A4, A5 và K80.

**Definition of Done (Sprint 7 / Phase 4):**
* Bấm `F9` hoàn tất hóa đơn và tự động in im lặng (không hiện hộp thoại Print Dialog) ra đúng 2 máy in đã cấu hình cho 2 mẫu.
* Kiểm tra vật lý & tự động xác nhận `Phiếu giao hàng` sạch 100% thông tin tài chính; hóa đơn dài > 20 dòng in rõ ràng trên A4, A5, K80.

---

## Phase 5: Công nợ, Sổ quỹ & Báo cáo Quản trị (Tuần 8–10)

> **Mục tiêu Phase (DoD):** Hoàn thiện nghiệp vụ Thu/Chi công nợ, Sổ quỹ, Toàn bộ Báo cáo Công nợ, Xuất–Nhập–Tồn (XNT + Thẻ kho), Lợi nhuận đa chiều, màn hình Tổng quan và xuất Excel; đối soát tự động khớp 100% (`XNT == Thẻ kho`, `Nợ cuối == Đầu + Phát sinh`), tải báo cáo 1 năm dữ liệu dưới 2 giây.

### Sprint 8 (Tuần 8): Sổ quỹ nâng cao, Thanh toán Công nợ & Đối soát Sổ cái

**Mục tiêu Sprint:** Hoàn chỉnh luồng thanh toán công nợ (theo hóa đơn hoặc thu/chi gộp), chi phí vận hành và quản lý sổ quỹ chi tiết.

* **Nghiệp vụ Thu/Chi Công nợ & Chi phí vận hành**
  * [x] **P5-S8-01** `[Application]` `P0` Xây dựng Use Case **Thu nợ Khách hàng & Trả nợ Nhà cung cấp** (`CashVouchers`):
    * Hỗ trợ **gắn trực tiếp với 1 hoặc nhiều hóa đơn chưa trả hết** (tự phân bổ số tiền thu/chi vào `PaidAmount` của từng hóa đơn, hoặc thu/chi gộp theo đối tác).
    * Ghi `DebtTransactions` (`Receivable` giảm hoặc `Payable` giảm), cập nhật `CurrentReceivable` / `CurrentPayable` của `Partner` trong Transaction khóa dòng đối tác.
  * [x] **P5-S8-02** `[Application]` `P1` Xây dựng Use Case **Ghi nhận Chi phí hoạt động** (`Category = OperatingExpense` trên `CashVouchers`, VD: tiền điện, lương, thuê kho, xăng xe giao hàng) để hạch toán vào Báo cáo Lợi nhuận ròng.
  * [x] **P5-S8-03** `[Application]` `P1` Xây dựng Use Case **Hủy Phiếu thu / Phiếu chi** (`Cancelled`, ghi lý do): sinh bút toán đảo trên `DebtTransactions` và hoàn lại `PaidAmount` trên hóa đơn gắn kèm (nếu có).

* **UI Sổ quỹ & Thanh toán Công nợ**
  * [x] **P5-S8-04** `[Web]` `P0` Nâng cấp màn hình **Sổ quỹ**: hiển thị 4 thẻ KPI (Quỹ đầu kỳ, Tổng thu, Tổng chi, Tồn quỹ cuối kỳ), lọc đa tiêu chí (Khoảng ngày, Loại phiếu, Danh mục, Phương thức `Tiền mặt` / `Chuyển khoản`), xuất Excel Sổ quỹ, in phiếu thu/chi A5.
  * [x] **P5-S8-05** `[Web]` `P0` Xây dựng **Modal Thu nợ / Trả nợ** tích hợp từ màn hình Đối tác & Chi tiết Công nợ: tải danh sách các hóa đơn còn nợ của đối tác, cho phép nhập tổng tiền và tự phân bổ FIFO hoặc tích chọn từng hóa đơn thanh toán.

**Definition of Done (Sprint 8):**
* Thu nợ/Trả nợ khớp đúng `CurrentReceivable`/`CurrentPayable` và số dư hóa đơn; chi phí vận hành ghi nhận đầy đủ; Sổ quỹ cân bằng `Tồn cuối = Tồn đầu + Thu - Chi`.

---

### Sprint 9 (Tuần 9): Báo cáo Công nợ & Báo cáo Xuất–Nhập–Tồn (Dapper)

**Mục tiêu Sprint:** Xây dựng tầng truy vấn Dapper tối ưu tốc độ cho 2 bộ báo cáo xương sống: Công nợ (Tổng hợp + Sổ chi tiết) và Xuất–Nhập–Tồn (XNT + Thẻ kho), đạt tốc độ `< 2s` trên dữ liệu 1 năm.

* **Tầng Truy vấn Dapper & Tối ưu Index**
  * [x] **P5-S9-01** `[Infra]` `P0` Cấu hình `IDbConnectionFactory` (Npgsql + Dapper) dùng chung trong `Accounting.Infrastructure`, viết SQL tối ưu (CTE / Window Functions) và kiểm tra `EXPLAIN ANALYZE` trên bộ dữ liệu giả lập 1 năm (100.000+ dòng `InventoryTransactions` & `DebtTransactions`).

* **Báo cáo Công nợ Phải thu & Phải trả (`PLAN.md` §3.4.1)**
  * [x] **P5-S9-02** `[Infra]` `P0` Viết Dapper Query **Báo cáo Tổng hợp Công nợ theo kỳ** (cho cả `Receivable` và `Payable`): tính chính xác `Nợ đầu kỳ` (tổng hợp trước `FromDate`), `Phát sinh tăng` (Bán/Mua), `Phát sinh giảm` (Thu/Chi/Trả hàng), `Nợ cuối kỳ`; hỗ trợ lọc đối tác có số dư `!= 0`.
  * [x] **P5-S9-03** `[Infra]` `P0` Viết Dapper Query **Sổ chi tiết Công nợ từng đối tác (Ledger)**: liệt kê từng chứng từ hóa đơn và phiếu thu/chi theo dòng thời gian, tính lũy kế số dư (`RunningBalance`) sau mỗi giao dịch.
  * [x] **P5-S9-04** `[Infra]` `P1` Xây dựng `DebtReportExcelExporter` (ClosedXML): xuất bảng Tổng hợp công nợ và mẫu **Biên bản / Bảng đối chiếu công nợ chi tiết gửi khách hàng** định dạng chuẩn kế toán Việt Nam (format ô tiền tệ `#,##0`, số lượng `#,##0.##`).

* **Báo cáo Xuất – Nhập – Tồn & Thẻ kho (`PLAN.md` §3.4.2)**
  * [x] **P5-S9-05** `[Infra]` `P0` Viết Dapper Query **Báo cáo Xuất – Nhập – Tồn (XNT)**: hiển thị song song **Số lượng** và **Giá trị (theo giá vốn)** cho 4 nhóm cột: `Tồn đầu kỳ`, `Nhập trong kỳ`, `Xuất trong kỳ`, `Tồn cuối kỳ`; lọc theo Nhóm hàng, Sản phẩm, khoảng thời gian.
  * [x] **P5-S9-06** `[Infra]` `P0` Viết Dapper Query **Thẻ kho (Stock Card)** cho từng `ProductId`: tra soát chi tiết từng lần nhập/xuất/hủy/điều chỉnh (`RefCode`, `RefType`, `QtyChange`, `UnitCost`, `TotalCostChange`, `BalanceQtyAfter`, `AvgCostAfter`).
  * [x] **P5-S9-07** `[Infra]` `P1` Xây dựng `InventoryReportExcelExporter` (ClosedXML): xuất báo cáo XNT (header gộp 2 tầng Số lượng & Giá trị, format ô tiền tệ `#,##0` và số lượng `#,##0.##`) và xuất Thẻ kho từng mã hàng.

* **Frontend Báo cáo Công nợ & XNT**
  * [x] **P5-S9-08** `[Web]` `P0` Xây dựng trang **Báo cáo Công nợ** (Tab Phải thu KH / Phải trả NCC, filter số dư khác 0, click tên đối tác mở Drawer **Sổ chi tiết Công nợ** + nút Xuất đối chiếu Excel).
  * [x] **P5-S9-09** `[Web]` `P0` Xây dựng trang **Báo cáo Xuất–Nhập–Tồn**: bảng 8 cột số liệu (SL + Giá trị cho Đầu/Nhập/Xuất/Cuối), kiểm chứng tự động cờ đối soát (`Tồn cuối = Tồn đầu + Nhập - Xuất`), click từng mã hàng mở ngay **Drawer Thẻ kho (Stock Card)**.

**Definition of Done (Sprint 9):**
* Dữ liệu Công nợ và XNT/Thẻ kho đối soát khớp 100%; thời gian phản hồi query trên tập dữ liệu 1 năm `< 2 giây`; xuất Excel mở không lỗi định dạng.

---

### Sprint 10 (Tuần 10): Báo cáo Lợi nhuận đa chiều, Tổng quan (Dashboard) & Phân quyền Báo cáo

**Mục tiêu Sprint:** Hoàn thiện Báo cáo Lợi nhuận (gộp/ròng đa chiều), màn hình Tổng quan KiotViet, khóa chặt quyền báo cáo nhạy cảm và viết bộ Test đối soát sổ cái tự động.

* **Báo cáo Lợi nhuận đa chiều (`PLAN.md` §3.4.3)**
  * [x] **P5-S10-01** `[Infra]` `P0` Viết Dapper Query **Báo cáo Lợi nhuận** tính chuẩn các chỉ tiêu:
    * `Doanh thu thuần` = Tổng bán hàng - Chiết khấu hóa đơn - Hàng bán bị trả lại.
    * `Lợi nhuận gộp` = Doanh thu thuần - Giá vốn hàng bán (`COGS` từ `UnitCostSnapshot`).
    * `Tỷ suất lợi nhuận gộp (%)` = `(Lợi nhuận gộp / Doanh thu thuần) * 100`.
    * `Lợi nhuận ròng` = Lợi nhuận gộp - Chi phí hoạt động (`CashVouchers` loại `OperatingExpense`).
  * [x] **P5-S10-02** `[Infra]` `P0` Hỗ trợ 4 góc nhìn đa chiều cho Báo cáo Lợi nhuận: (1) Theo Ngày / Tháng, (2) Theo từng Hóa đơn, (3) Theo Nhóm hàng / Sản phẩm, (4) Theo Khách hàng.
  * [x] **P5-S10-03** `[Infra]` `P1` Xây dựng `ProfitReportExcelExporter` (ClosedXML) xuất đầy đủ 4 tab/chế độ báo cáo lợi nhuận.
  * [x] **P5-S10-04** `[Api]` `P0` Áp dụng Policy `[Authorize(Roles = "Admin,Accountant")]` chặn hoàn toàn quyền truy cập API Báo cáo Lợi nhuận và các trường giá trị vốn trên Báo cáo XNT đối với `SalesStaff`.

* **Giao diện Báo cáo Lợi nhuận, Tổng quan & Test Đối soát**
  * [x] **P5-S10-05** `[Web]` `P0` Xây dựng trang **Báo cáo Lợi nhuận**: bộ lọc đa chiều, KPI summary cards, bảng dữ liệu chi tiết theo góc nhìn, biểu đồ xu hướng Doanh thu vs Lợi nhuận, nút Xuất Excel.
  * [x] **P5-S10-06** `[Web]` `P1` Xây dựng màn hình **Tổng quan (`Overview`)**:
    * Kết quả kinh doanh hôm nay (Số đơn, Doanh thu; Lợi nhuận gộp chỉ hiển thị nếu Role có quyền).
    * Biểu đồ doanh thu 7 ngày / 30 ngày gần nhất.
    * Danh sách **Cảnh báo tồn kho thấp** (`CurrentStock <= MinStock`) & Top 5 Khách hàng công nợ cao / Top hàng bán chạy.
  * [x] **P5-S10-07** `[Test]` `P0` Viết `LedgerReconciliationTests`: tự động kiểm chứng sau hàng loạt giao dịch hỗn hợp (Mua, Bán, Trả hàng, Thu/Chi, Hủy):
    * Tổng cột Tồn cuối XNT == Tổng số dư cuối trên từng Thẻ kho == Tổng `Products.CurrentStock` & giá trị tồn.
    * Tổng Công nợ cuối kỳ của toàn bộ đối tác == `Đầu kỳ + Phát sinh tăng - Phát sinh giảm` == Tổng `CurrentReceivable`/`CurrentPayable`.
    * Đo thời gian chạy các báo cáo trên dữ liệu giả lập 1 năm đảm bảo `< 2 giây`.

**Definition of Done (Sprint 10 / Phase 5):**
* Toàn bộ hệ thống Báo cáo (Công nợ, XNT, Thẻ kho, Lợi nhuận đa chiều) + Tổng quan + Xuất Excel hoàn chỉnh.
* Đối soát tự động pass 100%, query 1 năm dữ liệu `< 2s`.

---

## Phase 6: Đóng gói LAN, Sao lưu & Kiểm thử tải (Tuần 11–12)

> **Mục tiêu Phase (DoD):** Đủ cơ chế bảo vệ dữ liệu kế toán (Khóa sổ định kỳ, Audit Log, Backup `pg_dump` + Restore 1-click); đóng gói xong `ServerSetup.exe` & `ClientSetup.exe` cài mới trên Windows sạch dưới 10 phút; giả lập 5 máy trạm LAN đồng thời chốt hóa đơn không sai lệch tồn kho hay deadlock.

### Sprint 11 (Tuần 11): Khóa sổ định kỳ, Audit Log & Sao lưu/Khôi phục PostgreSQL

**Mục tiêu Sprint:** Bổ sung lớp bảo vệ toàn vẹn dữ liệu chuẩn kế toán doanh nghiệp và cơ chế Disaster Recovery tự động không phụ thuộc internet.

* **Khóa sổ định kỳ (`PeriodLocks`) (`PLAN.md` §3.1)**
  * [x] **P6-S11-01** `[Application]` `P0` Xây dựng `PeriodLockService` & API quản lý kỳ khóa sổ (chọn ngày chốt sổ tháng/quý, chỉ `Admin` hoặc `Accountant` trưởng được thao tác).
  * [x] **P6-S11-02** `[Application]` `P0` Tích hợp Guard kiểm tra `TransactionDate > CurrentLockDate` vào **tất cả** Use Case Tạo / Sửa / Hủy chứng từ (`PurchaseInvoices`, `SalesInvoices`, `CashVouchers`, `PurchaseReturns`, `SalesReturns`, Điều chỉnh tồn/nợ); trả về thông báo lỗi chuẩn tiếng Việt khi chứng từ thuộc kỳ đã khóa.
  * [x] **P6-S11-03** `[Web]` `P1` Xây dựng UI **Khóa sổ kế toán** trong mục `Thiết lập`: hiển thị lịch sử khóa/mở khóa sổ, chọn ngày khóa sổ mới kèm hộp thoại xác nhận.

* **Nhật ký Kiểm toán (`AuditLogs`) (`PLAN.md` §3.1)**
  * [x] **P6-S11-04** `[Infra]` `P0` Xây dựng cơ chế ghi `AuditLogs` (EF Core Interceptor / Audit Helper) tự động lưu: `UserId`, `UserName`, `Timestamp`, `MachineName` (nhận từ client header hoặc DesktopShell), `EntityName`, `EntityId`, `Action`, `BeforeJson`, `AfterJson` cho mọi thao tác Tạo/Sửa/Hủy hóa đơn, đổi giá bán mặc định, thu/chi công nợ, khóa sổ.
  * [x] **P6-S11-05** `[Web]` `P1` Xây dựng màn hình **Nhật ký hệ thống (Audit Log)** trong mục `Thiết lập` (chỉ `Admin` xem): lọc theo người dùng, máy trạm, khoảng ngày, loại nghiệp vụ; xem diff Giá trị Trước / Sau dạng bảng dễ đọc.

* **Sao lưu & Khôi phục Dữ liệu (`PLAN.md` §8.3)**
  * [x] **P6-S11-06** `[Infra]` `P0` Xây dựng `PgBackupBackgroundService` trên `Accounting.Api`:
    * Đọc đường dẫn `pg_dump.exe`, thư mục lưu chính, thư mục đồng bộ phụ (ổ đĩa thứ 2 / NAS nội bộ / thư mục Google Drive hoặc OneDrive trên máy chủ) và khung giờ chạy tự động (mặc định `22:00` hằng ngày).
    * Thực thi `pg_dump -Fc` (custom format) -> nén `.zip` kèm metadata phiên bản DB -> sao chép sang thư mục dự phòng -> tự động xóa các bản backup cũ hơn **30 ngày**.
  * [x] **P6-S11-07** `[Api]` `P0` Xây dựng API kích hoạt **Backup thủ công ngay** và **Restore 1-click** từ danh sách file backup (khóa truy cập tạm thời, ngắt kết nối active tới DB, chạy `pg_restore --clean --if-exists`, xác minh schema và ghi log kết quả).
  * [x] **P6-S11-08** `[Web]` `P1` Xây dựng màn hình **Sao lưu & Phục hồi** trong mục `Thiết lập`: cấu hình giờ backup, chọn thư mục chính & thư mục đồng bộ phụ (gọi dialog chọn thư mục qua C# Bridge), danh sách bản sao lưu 30 ngày gần nhất, nút "Sao lưu ngay" và nút "Khôi phục (Restore)".

**Definition of Done (Sprint 11):**
* Không thể tạo/sửa/hủy bất kỳ chứng từ nào trước ngày khóa sổ.
* Mọi thao tác nhạy cảm có bản ghi `AuditLogs` đầy đủ `MachineName` và Before/After.
* Backup tự động tạo được file `.zip` chuẩn `pg_dump`, sync sang thư mục phụ, giữ vòng 30 ngày và Restore 1-click phục hồi dữ liệu thành công.

---

### Sprint 12 (Tuần 12): Bộ cài đặt LAN (`ServerSetup` / `ClientSetup`), Kiểm thử tải & UAT

**Mục tiêu Sprint:** Hoàn thiện bộ cài đặt một chạm cho máy không rành IT, vượt qua bài test áp lực đa máy LAN và test bất biến kế toán ngẫu nhiên.

* **Windows Service & Bộ cài đặt Inno Setup (`PLAN.md` §2, §6, §8.2)**
  * [x] **P6-S12-01** `[Api]` `P0` Cấu hình `Accounting.Api` chạy ổn định dưới dạng **Windows Service** (`Microsoft.Extensions.Hosting.WindowsServices`, tên service `LanAccountingServer`, tự khởi động `Automatic` cùng Windows và tự phục hồi khi lỗi).
  * [ ] **P6-S12-02** `[Installer]` `P0` Xây dựng script Inno Setup `installer/ServerSetup.iss` xuất ra **`ServerSetup.exe`**:
    * Đóng gói `Accounting.Api` (self-contained `.NET 10`), `Accounting.DesktopShell`, `accounting-web` build tĩnh (phục vụ trực tiếp từ Kestrel/WebView2), PostgreSQL 16 Silent Installer (hoặc kiểm tra nếu đã có) và WebView2 Runtime Bootstrapper.
    * Tự động chạy script khởi tạo user/database PostgreSQL, chạy EF Core migration, đăng ký và khởi động Windows Service cổng `5000`.
    * Tự động thêm **Windows Firewall Inbound Rule** chỉ mở cổng TCP `5000` cho profile `Private` và `Domain` (chặn `Public` / không mở ra Internet).
    * Hiển thị địa chỉ IP LAN hiện tại của máy chủ ngay bước hoàn tất cài đặt để người dùng nhập sang các máy trạm.
  * [ ] **P6-S12-03** `[Installer]` `P0` Xây dựng script Inno Setup `installer/ClientSetup.iss` xuất ra **`ClientSetup.exe`**:
    * Gói cài đặt nhẹ chỉ gồm `Accounting.DesktopShell` + WebView2 Bootstrapper (không cài PostgreSQL, không cài Windows Service).
    * Mở sẵn dialog nhập IP Server LAN ở lần chạy đầu tiên.

* **Kiểm thử Bất biến Kế toán, Tải đa máy LAN & UAT (`PLAN.md` §8.1, §8.4)**
  * [x] **P6-S12-04** `[Test]` `P0` Xây dựng bộ **Automated Accounting Invariants Test** (`Accounting.Integration.Tests`): sinh chuỗi giao dịch ngẫu nhiên phức hợp (**Mua nhiều lô -> Bán -> Thu/Chi nợ -> Hủy phiếu mua cũ -> Nhập bù -> Trả hàng -> Bán tiếp**) và kiểm chứng các phương trình kế toán cân bằng tuyệt đối đến từng đồng (`0.00`).
  * [x] **P6-S12-05** `[Test]` `P0` Viết **Multi-Client LAN Concurrency Load Test**: dùng `k6` hoặc xUnit parallel tasks giả lập **5 máy trạm LAN đồng thời** liên tục chốt hóa đơn bán hàng có trùng lặp `ProductId` và `PartnerId`:
    * Xác nhận 0 Deadlock, 0 Race Condition, `CurrentStock == Sum(InventoryTransactions.QtyChange)`, `CurrentReceivable == Sum(DebtTransactions.AmountChange)`.
  * [ ] **P6-S12-06** `[Test]` `P0` Thực hiện **UAT & Clean Windows Install Test** trên máy ảo Windows 10/11 sạch (không có sẵn .NET SDK / Node / Postgres):
    * Đo thời gian cài đặt `ServerSetup.exe` & `ClientSetup.exe` (`< 10 phút`).
    * Kiểm thử luồng End-to-End thực tế: Import 1.000 SP -> Nhập hàng -> Bán 20+ dòng -> `F9` In kép A5/K80 -> Thu nợ -> Xem XNT/Công nợ/Lợi nhuận -> Xuất Excel -> Khóa sổ -> Backup & Restore.
  * [x] **P6-S12-07** `[Installer]` `P2` Soạn tài liệu hướng dẫn ngắn (Deployment & Troubleshooting Checklist): đặt IP LAN tĩnh trên Windows, xử lý Firewall mạng LAN, đổi máy in mặc định và quy trình khôi phục dữ liệu khi thay máy chủ.

**Definition of Done (Sprint 12 / Phase 6):**
* Cài đặt mới trên máy Windows sạch hoàn tất dưới 10 phút (cả Server và Client).
* Pass 100% Accounting Invariants Test và Load Test 5 máy trạm LAN đồng thời (0 sai lệch tồn kho, 0 deadlock).
* Sẵn sàng bàn giao & triển khai vận hành thực tế tại doanh nghiệp.

---

## Checklist Nghiệm thu KPI Toàn Dự án (Từ PLAN.md)

| Hạng mục kiểm chứng | Chỉ tiêu mục tiêu | Sprint xác nhận | Trạng thái |
| :--- | :--- | :--- | :--- |
| Import danh mục hàng hóa Excel | 1.000 mã hàng `< 3 giây` | Sprint 3 | [x] |
| Tìm kiếm không dấu & quét Barcode | Phản hồi `< 150ms` | Sprint 3 | [x] |
| Thuật toán Giá vốn MAC & Replay lùi ngày | Khớp 100% Excel mẫu, dùng `decimal` chuẩn | Sprint 4 – 5 | [x] |
| Bảo mật giá vốn/lợi nhuận Role Bán hàng | Loại bỏ khỏi API JSON (không chỉ ẩn UI) | Sprint 1 & 6 | [x] |
| In Kép (Dual Print) & Silent Print | 1 click/F9 ra 2 mẫu đúng máy in, Phiếu giao ẩn 100% giá/nợ | Sprint 7 | [x] |
| Khả năng in hóa đơn dài | `> 20 dòng` không cắt chữ/vỡ bảng trên A4, A5, K80 | Sprint 7 | [x] |
| Hiệu năng báo cáo & đối soát sổ cái | Dữ liệu 1 năm tải `< 2 giây`, XNT & Công nợ khớp 100% | Sprint 9 – 10 | [x] |
| Sao lưu & Khôi phục | Auto `pg_dump` zip giữ 30 ngày + Restore 1-click | Sprint 11 | [x] |
| Cài đặt & Chịu tải đa máy LAN | Cài máy sạch `< 10 phút`; 5 máy đồng thời 0 sai lệch/deadlock | Sprint 12 | [ ] |
