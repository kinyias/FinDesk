<p align="center">
  <img src="docs/docs/src/assets/findesk-banner.jpg" alt="FinDesk — Phần mềm Kế toán & Bán hàng Nội địa (LAN)" width="100%" />
</p>

# FinDesk — Phần mềm Kế toán & Bán hàng Nội địa (LAN)

**FinDesk** (`LanAccountingSuite`) là ứng dụng kế toán bán hàng, quản lý kho và công nợ chạy nội địa (On-premise) trên hệ điều hành Windows theo mô hình **C# Hybrid React** (WPF + WebView2 + React + ASP.NET Core + PostgreSQL), hỗ trợ vận hành đa máy trạm trên **mạng LAN nội bộ** theo phong cách thao tác nhanh, mật độ dữ liệu cao.

---

## Mục lục

- [Video demo](#video-demo)
- [Tính năng nổi bật](#tính-năng-nổi-bật)
- [Kiến trúc & Công nghệ](#kiến-trúc--công-nghệ)
- [Cấu trúc thư mục](#cấu-trúc-thư-mục)
- [Hướng dẫn chạy môi trường phát triển](#hướng-dẫn-chạy-môi-trường-phát-triển)
- [Kiểm thử (Testing)](#kiểm-thử-testing)
- [Đóng gói & Triển khai mạng LAN](#đóng-gói--triển-khai-mạng-lan)
- [Tài liệu liên quan](#tài-liệu-liên-quan)

---

## Video demo

<p align="center">
  <img src="docs/docs/src/findesk.avif" alt="FinDesk Demo" width="100%" />
</p>

> Nếu video không hiển thị trực tiếp trên trình xem Markdown hiện tại, bạn có thể mở trực tiếp tại [docs/docs/src/findesk.webm](docs/docs/src/findesk.webm).

---

## Tính năng nổi bật

- **Vận hành mạng LAN thời gian thực:** Một máy chủ trung tâm chạy ASP.NET Core Windows Service (`LanAccountingServer`) + PostgreSQL 16; nhiều máy trạm dùng Desktop Shell (hoặc trình duyệt LAN) kết nối đồng thời, đồng bộ tồn kho và trạng thái kết nối tức thời qua **SignalR** (`/hubs/lan-sync`).
- **Nhập hàng & Giá vốn Bình quân gia quyền di động (MAC):** Lập phiếu nhập hàng, phân bổ chi phí mua hàng, trả hàng nhập; tự động tính giá vốn bình quân gia quyền di động và chạy `RecalculateCostEngine` để tính lại giá vốn khi phát sinh sửa/hủy chứng từ lùi ngày.
- **Bán hàng (POS) & In Kép tách biệt (Dual Print):**
  - Màn hình bán hàng tối ưu tốc độ, tìm kiếm không dấu/SKU/mã vạch, khóa đồng thời theo mã hàng (`ProductId`) tránh xuất âm khi nhiều máy trạm chốt đơn cùng lúc.
  - Từ cùng một hóa đơn, xuất **2 mẫu in độc lập** với máy in và khổ giấy (`A4`, `A5`, `K80`) cấu hình riêng qua cầu nối **WebView2 Silent Print**:
    - **Phiếu giao hàng:** Chỉ hiển thị thông tin giao nhận, mã/tên hàng, ĐVT, số lượng (ẩn hoàn toàn đơn giá, chiết khấu, thành tiền, công nợ).
    - **Hóa đơn bán hàng:** Hiển thị đầy đủ đơn giá, chiết khấu, thành tiền, thanh toán, nợ cũ, nợ hiện tại và mã QR chuyển khoản.
- **Danh mục, Kiểm kho, Đối tác & Sổ quỹ:**
  - Quản lý Hàng hóa, Nhóm hàng, Đơn vị tính; Import/Export Excel (`ClosedXML`); Phiếu kiểm kho điều chỉnh tồn.
  - Quản lý Khách hàng & Nhà cung cấp; Sổ quỹ Thu/Chi gắn hóa đơn hoặc thanh toán công nợ gộp, hỗ trợ in phiếu thu/chi.
- **Hệ thống Báo cáo Kế toán:**
  - Báo cáo Công nợ phải thu / phải trả & Sổ chi tiết công nợ.
  - Báo cáo Xuất – Nhập – Tồn (theo số lượng & giá trị vốn) kèm Thẻ kho.
  - Báo cáo Lợi nhuận đa chiều (chỉ hiển thị với vai trò được phép xem giá vốn).
  - Xuất báo cáo ra Excel (`.xlsx`).
- **Phân quyền, Kiểm toán & Sao lưu tự động:**
  - Xác thực JWT Bearer, băm mật khẩu `Argon2`, 3 nhóm quyền gốc (`Admin`, `Accountant`, `SalesStaff`), Backend tự động loại bỏ các trường giá vốn/lợi nhuận khỏi JSON trả về cho tài khoản không có quyền.
  - Hỗ trợ Khóa sổ định kỳ, Nhật ký kiểm toán (Audit Log), sao lưu tự động PostgreSQL (`pg_dump`) và khôi phục 1-click (`pg_restore`) kèm chế độ bảo trì.

---

## Kiến trúc & Công nghệ

| Thành phần | Công nghệ | Vai trò |
| :--- | :--- | :--- |
| **Backend API & LAN Server** | ASP.NET Core (`.NET 10`), SignalR, Serilog, Swashbuckle | Xử lý nghiệp vụ kế toán, JWT Auth, đồng bộ LAN thời gian thực, chạy dưới dạng Windows Service (`LanAccountingServer`) |
| **Truy cập dữ liệu** | PostgreSQL 16 (`pg_trgm`, `unaccent`), EF Core 10, Dapper | EF Core cho nghiệp vụ ghi & Migration; Dapper tối ưu truy vấn báo cáo |
| **Desktop Shell (Hybrid Host)** | C# WPF (`.NET 10.0-windows`) + Microsoft Edge WebView2 | Đóng gói ứng dụng Windows, cầu nối C# ↔ JS để in im lặng (Silent Print), chọn máy in cục bộ & cấu hình IP máy chủ LAN |
| **Frontend UI** | React 18, TypeScript 5.7, Vite 6, Ant Design 5, Tailwind CSS | Giao diện tiếng Việt (`viVN`), quản lý state bằng TanStack Query & Zustand |
| **Excel & In ấn** | ClosedXML, HTML/CSS Print Templates, `qrcode` | Import/Export danh mục và báo cáo `.xlsx`; in khổ `A4`, `A5`, `K80` |
| **Kiểm thử & Đóng gói** | xUnit, `Microsoft.AspNetCore.Mvc.Testing`, Vitest, Inno Setup 6 | Kiểm thử tự động Domain/Integration/Print và đóng gói `ServerSetup.exe`, `ClientSetup.exe` |

---

## Cấu trúc thư mục

```text
FinDesk/
├── src/
│   ├── Accounting.Domain/            # Entities, Enums, hằng số và logic miền cốt lõi
│   ├── Accounting.Application/       # Use Cases, DTOs, Validators, RecalculateCostEngine
│   ├── Accounting.Infrastructure/    # EF Core DbContext, Migrations, Dapper Reports, Seeder, Backup
│   ├── Accounting.Api/               # ASP.NET Core Web API, SignalR Hub (/hubs/lan-sync), Windows Service Host
│   ├── Accounting.DesktopShell/      # C# WPF + WebView2 Host, Silent Print Bridge, cấu hình Server/Client
│   └── accounting-web/               # Frontend React + TypeScript + Vite + Ant Design
│       ├── src/api/                  # HTTP client, endpoints, SignalR client
│       ├── src/bridge/               # Giao tiếp WebView2 với C# DesktopShell
│       ├── src/features/             # auth, overview, products, purchases, sales, stocktakes, partners, cashbook, reports, settings
│       └── src/print-templates/      # DeliveryNoteTemplate, SalesInvoiceTemplate, CashVoucherTemplate
├── tests/
│   ├── Accounting.Domain.Tests/      # Unit test giá vốn MAC, tính lại sổ kho, chuẩn hóa tiếng Việt
│   └── Accounting.Integration.Tests/ # Integration test PostgreSQL, RBAC, concurrency LAN, đối soát sổ cái
├── docker/
│   └── postgres/init/                # Script khởi tạo findesk_dev, findesk_test và extensions
├── installer/                        # Script build phát hành (build-release.ps1) & Inno Setup (ServerSetup.iss, ClientSetup.iss)
├── docs/                             # Tài liệu triển khai & xử lý sự cố LAN
├── docker-compose.yml                # PostgreSQL 16 phục vụ dev & integration test
└── LanAccountingSuite.sln            # Solution .NET chính
```

---

## Hướng dẫn chạy môi trường phát triển

### 1. Yêu cầu tiên quyết

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js](https://nodejs.org/) (kèm `npm`)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (hoặc PostgreSQL 16 cài cục bộ có extension `pg_trgm` và `unaccent`)
- Windows 10/11 + Microsoft Edge WebView2 Runtime (nếu chạy `Accounting.DesktopShell`)

### 2. Khởi tạo PostgreSQL

Sao chép file cấu hình mẫu và khởi động container PostgreSQL 16:

```powershell
copy .env.example .env
docker compose up -d
```

Container mặc định mở cổng `5432`, khởi tạo sẵn 2 cơ sở dữ liệu `findesk_dev` và `findesk_test` (tài khoản mặc định: `findesk` / `findesk_dev_password`).

### 3. Chạy Migration, Seed dữ liệu & Backend API

Chạy migration và khởi tạo dữ liệu gốc (vai trò, tài khoản quản trị mặc định, đơn vị tính, khách lẻ):

```powershell
dotnet run --project src/Accounting.Api -- --migrate-only
```

Nếu muốn nạp kèm **dữ liệu mẫu** (ngành hàng demo) để trải nghiệm nhanh:

```powershell
# Nạp dữ liệu demo (bỏ qua nếu đã có dữ liệu)
dotnet run --project src/Accounting.Api -- --seed-paint-demo

# Hoặc reset toàn bộ dữ liệu demo
dotnet run --project src/Accounting.Api -- --reset-paint-demo
```

> **Tài khoản đăng nhập mặc định:** `admin` / `Admin@123` (hãy đổi mật khẩu ngay sau lần đăng nhập đầu tiên).

Khởi chạy Backend API (lắng nghe tại `http://0.0.0.0:5000`, Swagger UI ở môi trường Development tại `http://localhost:5000/swagger`):

```powershell
dotnet run --project src/Accounting.Api
```

### 4. Chạy Frontend (`accounting-web`)

Mở một terminal mới và chạy Vite dev server (mặc định tại `http://localhost:5173`):

```powershell
cd src/accounting-web
npm install
npm run dev
```

### 5. Chạy Desktop Shell (Tùy chọn)

`src/Accounting.DesktopShell/appsettings.json` mặc định trỏ `ServerUrl` về `http://localhost:5000` và `UiUrl` về `http://localhost:5173`:

```powershell
dotnet run --project src/Accounting.DesktopShell
```

---

## Kiểm thử (Testing)

### Backend (.NET Domain & Integration Tests)

Đảm bảo PostgreSQL container đang chạy (Integration Tests sử dụng database `findesk_test` trên `localhost:5432`):

```powershell
dotnet test LanAccountingSuite.sln
```

### Frontend (Vitest)

Chạy unit test cho các mẫu in (`DeliveryNoteTemplate`, `SalesInvoiceTemplate`, `CashVoucherTemplate`) và `printDispatcher`:

```powershell
cd src/accounting-web
npm test
```

---

## Đóng gói & Triển khai mạng LAN

Dự án cung cấp script tự động build Frontend, publish self-contained `.NET 10` (`win-x64`) và biên dịch 2 bộ cài đặt Windows bằng Inno Setup 6:

```powershell
.\installer\build-release.ps1
```

Kết quả đầu ra nằm trong `installer/Output/`:
- `ServerSetup.exe` — Cài đặt cho **Máy chủ LAN** (WebView2, PostgreSQL 16, migration DB, đăng ký Windows Service `LanAccountingServer`, mở Firewall nội bộ cổng TCP `5000`).
- `ClientSetup.exe` — Cài đặt gọn nhẹ cho **Máy trạm LAN** (chỉ gồm `Accounting.DesktopShell` và WebView2 Runtime).

---

## Tài liệu liên quan

- [Kế hoạch kiến trúc & đặc tả nghiệp vụ (`PLAN.md`)](PLAN.md)
- [Hướng dẫn triển khai LAN & xử lý sự cố (`docs/DEPLOYMENT_GUIDE.md`)](docs/DEPLOYMENT_GUIDE.md)
- [Hướng dẫn đóng gói bộ cài đặt (`installer/README.md`)](installer/README.md)
