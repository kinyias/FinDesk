# PLAN.md — FinDesk: Phần mềm Kế toán & Bán hàng Nội địa (C# Hybrid React · LAN)

## 1. Tổng quan & Mục tiêu Dự án

Xây dựng ứng dụng kế toán bán hàng và quản lý kho chạy trên máy tính nội địa (On-premise) theo mô hình **C# Hybrid React**, mang trải nghiệm thao tác nhanh, mật độ dữ liệu cao theo phong cách **KiotViet**, hỗ trợ triển khai đa máy trên **mạng LAN nội bộ** với độ chính xác kế toán chuẩn doanh nghiệp.

### Phạm vi nghiệp vụ cốt lõi
* **Nhập hàng & Giá vốn:** Lập hóa đơn mua vào, phân bổ chi phí mua hàng (nếu có), tự động tính **Giá vốn bình quân gia quyền di động** và hỗ trợ tính lại giá vốn khi sửa/hủy chứng từ quá khứ.
* **Bán hàng & In ấn tách biệt (Dual Print):** Lập hóa đơn bán ra có đơn giá, chiết khấu, thanh toán/ghi nợ; xuất trực tiếp **2 mẫu in độc lập từ cùng 1 hóa đơn**:
  * **Phiếu giao hàng:** Chỉ hiển thị thông tin hàng hóa, đơn vị tính, số lượng, quy cách (ẩn hoàn toàn đơn giá, thành tiền, công nợ).
  * **Phiếu tính tiền / Hóa đơn bán hàng:** Hiển thị đầy đủ đơn giá, chiết khấu, thành tiền, thanh toán, công nợ cũ và công nợ mới.
* **Hệ thống Báo cáo quản trị & Kế toán:**
  * Công nợ phải thu (Khách hàng) và công nợ phải trả (Nhà cung cấp).
  * Báo cáo Xuất – Nhập – Tồn (theo cả số lượng và giá trị vốn).
  * Báo cáo Lợi nhuận (Doanh thu thuần, Giá vốn hàng bán, Lợi nhuận gộp, Lợi nhuận ròng).
* **Vận hành mạng LAN:** Một máy làm Máy chủ (Server) lưu dữ liệu tập trung; nhiều máy trạm (Client) trong mạng LAN cùng thao tác bán hàng, nhập kho, xem báo cáo theo phân quyền và đồng bộ thời gian thực.

---

## 2. Kiến trúc Công nghệ (C# Hybrid React + LAN)

Để vừa đạt cảm giác ứng dụng Desktop nội địa (tốc độ cao, in thẳng không hộp thoại, không phụ thuộc Internet) vừa dễ mở rộng nhiều máy trên mạng LAN, hệ thống sử dụng kiến trúc **Hybrid Desktop Shell kết hợp Local LAN Server**.

| Thành phần | Công nghệ đề xuất | Vai trò & Lý do lựa chọn |
| :--- | :--- | :--- |
| **Backend API & LAN Server** | **ASP.NET Core (.NET 10 LTS)** | Xử lý toàn bộ nghiệp vụ kế toán, phân quyền JWT, đồng bộ thời gian thực qua **SignalR**. Chạy dưới dạng Windows Service trên máy chủ LAN. |
| **Desktop Shell (Hybrid Host)** | **C# WPF + Microsoft WebView2** (hoặc **Photino.NET**) | Đóng gói ứng dụng thành file `.exe` chạy trên Windows. Cung cấp cầu nối **C# <-> JS Bridge** để in im lặng (Silent Print), chọn máy in theo từng mẫu phiếu, lưu cấu hình IP Server LAN. |
| **Frontend UI** | **React 18 + TypeScript + Vite** | Giao diện SPA tốc độ cao, chạy bên trong WebView2 (hoặc trình duyệt trên máy trạm phụ). |
| **UI Kit & Data Grid** | **Ant Design 5** + **Tailwind CSS** + **TanStack Query** + **Zustand** | Phù hợp nhất với phong cách KiotViet: bảng dữ liệu mật độ cao (Compact Table), bộ lọc cạnh trái, phím tắt điều hướng nhanh, DateRangePicker chuẩn tiếng Việt, kết hợp utility-first CSS linh hoạt. |
| **Cơ sở dữ liệu (DBMS)** | **PostgreSQL 16** (hoặc SQL Server Express) | Đảm bảo **ACID**, khóa giao dịch an toàn khi nhiều máy LAN ghi đồng thời (khắc phục hoàn toàn nhược điểm khóa file của SQLite). |
| **Truy vấn dữ liệu** | **EF Core 10** (Ghi/Nghiệp vụ) + **Dapper** (Báo cáo) | EF Core đảm bảo tính toàn vẹn nghiệp vụ và Migration; Dapper tối ưu tốc độ tổng hợp báo cáo XNT, Công nợ, Lợi nhuận trên hàng trăm nghìn dòng dữ liệu. |
| **In ấn & Xuất file** | **HTML/CSS Print Engine (WebView2 Silent Print)** + **ClosedXML** | Dễ tùy biến mẫu in A4, A5, K80; xuất báo cáo Excel `.xlsx` chuẩn định dạng kế toán. |

### Mô hình Triển khai Mạng LAN
1. **Chế độ Máy chủ (Server Mode):** Cài đặt trên 1 máy tính trung tâm (gán IP LAN tĩnh, ví dụ `192.168.1.100`). Máy này chạy PostgreSQL + ASP.NET Core Windows Service (cổng `5000`) + ứng dụng Desktop để làm việc trực tiếp.
2. **Chế độ Máy trạm (Client Mode):** Các máy tính khác trong mạng LAN cài đặt bản Desktop nhẹ (không cần cài Database), chỉ cần nhập địa chỉ máy chủ `http://192.168.1.100:5000` ở lần mở đầu tiên. Ứng dụng tự kết nối API, nhận cập nhật tồn kho qua SignalR và dùng máy in cục bộ của chính máy trạm đó.

---

## 3. Đặc tả Nghiệp vụ Kế toán Chuẩn Doanh nghiệp

### 3.1. Nguyên tắc toàn vẹn dữ liệu kế toán
* **Không xóa cứng chứng từ đã chốt:** Hóa đơn mua/bán ở trạng thái `Completed` không được xóa khỏi database. Khi sai sót, người dùng thực hiện **Hủy phiếu** (ghi nhận lý do hủy, sinh bút toán đảo ngược kho và công nợ) hoặc tạo phiếu điều chỉnh.
* **Độ chính xác kiểu số:** Mọi trường tiền tệ sử dụng `NUMERIC(18, 2)` (C# `decimal`), số lượng và đơn giá sử dụng `NUMERIC(18, 4)`. Tuyệt đối không dùng `float` hoặc `double`.
* **Khóa sổ định kỳ (Period Locking):** Cho phép kế toán trưởng chốt sổ theo tháng/quý. Không cho phép tạo, sửa, hủy chứng từ có ngày phát sinh trước ngày khóa sổ.
* **Nhật ký kiểm toán (Audit Log):** Ghi lại mọi thao tác quan trọng (Tạo/Sửa/Hủy hóa đơn, đổi giá bán, thu chi công nợ) kèm `UserId`, `Timestamp`, `MachineName`, giá trị trước và sau thay đổi.

### 3.2. Thuật toán Giá vốn trung bình (Bình quân gia quyền di động)
Hệ thống áp dụng phương pháp **Bình quân gia quyền di động (Moving Weighted Average — MAC)**, cập nhật ngay tại thời điểm chốt phiếu nhập hàng:

$$\text{Giá vốn mới} = \frac{(Q_{\text{tồn cũ}} \times C_{\text{vốn cũ}}) + (Q_{\text{nhập}} \times P_{\text{nhập thực tế}})}{Q_{\text{tồn cũ}} + Q_{\text{nhập}}}$$

Trong đó:
* $P_{\text{nhập thực tế}} = \text{Đơn giá mua} - \text{Chiết khấu phân bổ} + \text{Chi phí vận chuyển/khác phân bổ}$.
* Khi lập hóa đơn bán hàng, hệ thống ghi cứng giá vốn tại thời điểm xuất (`UnitCostSnapshot`) vào từng dòng chi tiết bán hàng (`SalesInvoiceItems`) để cố định lợi nhuận của hóa đơn.

**Xử lý các tình huống thực tế (Edge Cases):**
* **Nhập/Hủy hóa đơn lùi ngày (Backdated):** Khi người dùng thêm phiếu nhập của ngày hôm qua hoặc hủy một phiếu nhập cũ, hệ thống kích hoạt dịch vụ `RecalculateCostEngine` chạy trong một Transaction khóa theo mã hàng (`ProductId`), phát lại (replay) toàn bộ sổ thẻ kho từ thời điểm chứng từ bị ảnh hưởng đến hiện tại để cập nhật lại giá vốn bình quân và giá vốn trên các hóa đơn bán sau thời điểm đó.
* **Kiểm soát xuất âm kho:** Mặc định bật cấu hình **Chặn xuất âm** để tránh sai lệch giá vốn. Nếu doanh nghiệp bật chế độ cho phép bán âm (nhập hóa đơn mua sau), giá vốn tạm tính theo giá vốn gần nhất và tự động chạy `RecalculateCostEngine` ngay khi nhập bù hàng.
* **Hàng trả lại (mở rộng):** Trả hàng nhập giảm tồn theo đúng giá nhập của phiếu gốc; Khách trả hàng bán nhập lại kho theo giá vốn của hóa đơn bán gốc.

### 3.3. Nghiệp vụ Bán hàng & Cơ chế In 2 Mẫu Độc Lập
Từ một màn hình lập hóa đơn bán hàng duy nhất, dữ liệu hóa đơn chứa đầy đủ thông tin tài chính, nhưng tầng In ấn áp dụng **2 Template riêng biệt**:

| Tiêu chí | Mẫu 1: Phiếu Giao Hàng (`DeliveryNote`) | Mẫu 2: Phiếu Tính Tiền / Hóa Đơn (`SalesInvoice`) |
| :--- | :--- | :--- |
| **Mục đích** | Giao cho tài xế, thủ kho, người nhận hàng kiểm đếm thực tế. | Giao cho kế toán, thu ngân, khách hàng đối chiếu thanh toán. |
| **Thông tin hiển thị** | Mã phiếu, ngày giờ, tên/SĐT/địa chỉ giao hàng, STT, Mã hàng, Tên hàng, ĐVT, **Số lượng**, Ghi chú giao nhận, chữ ký 3 bên (Người lập – Người giao – Người nhận). | Toàn bộ thông tin hàng hóa + **Đơn giá**, Chiết khấu, **Thành tiền**, Tổng tiền hàng, Giảm giá, Khách đã trả, **Nợ cũ**, **Tổng nợ hiện tại**, Số tiền bằng chữ, QR chuyển khoản. |
| **Thông tin ẩn tuyệt đối** | Đơn giá, chiết khấu, thành tiền, tổng tiền, công nợ. | Không ẩn. |
| **Cấu hình máy in** | Cho phép gán máy in mặc định riêng (VD: Máy in kho A5). | Cho phép gán máy in mặc định riêng (VD: Máy in quầy A4/K80). |
| **Thao tác nhanh** | Phím tắt `F9` (Lưu & In cả 2), `Alt + 1` (In phiếu giao), `Alt + 2` (In phiếu tiền). | Hỗ trợ in lại bất kỳ mẫu nào từ lịch sử hóa đơn. |

### 3.4. Hệ thống Báo cáo Kế toán
1. **Báo cáo Công nợ Phải thu (Khách hàng) & Phải trả (Nhà cung cấp):**
   * Bảng tổng hợp theo kỳ: `Nợ đầu kỳ` + `Phát sinh tăng (Bán hàng/Mua hàng)` - `Phát sinh giảm (Thu tiền/Chi tiền/Trả hàng)` = `Nợ cuối kỳ`.
   * Sổ chi tiết công nợ từng đối tác (Ledger): Liệt kê từng hóa đơn và phiếu thu/chi theo dòng thời gian, tính lũy kế số dư sau mỗi giao dịch.
   * Tùy chọn lọc đối tác có số dư khác 0, xuất Excel đối chiếu công nợ gửi khách hàng.
2. **Báo cáo Xuất – Nhập – Tồn (XNT):**
   * Hiển thị song song **Số lượng** và **Giá trị (theo giá vốn)** cho 4 nhóm cột: Tồn đầu kỳ, Nhập trong kỳ, Xuất trong kỳ, Tồn cuối kỳ.
   * Click vào từng mã hàng mở ngay **Thẻ kho (Stock Card)** để tra soát từng lần nhập/xuất và biến động giá vốn.
   * Công thức kiểm chứng tự động: $\text{Tồn cuối} = \text{Tồn đầu} + \text{Nhập} - \text{Xuất}$.
3. **Báo cáo Lợi nhuận:**
   * $\text{Doanh thu thuần} = \text{Tổng tiền bán hàng} - \text{Chiết khấu hóa đơn} - \text{Hàng bán bị trả lại}$.
   * $\text{Lợi nhuận gộp} = \text{Doanh thu thuần} - \text{Giá vốn hàng bán (COGS)}$.
   * $\text{Tỷ suất lợi nhuận gộp (\%)} = \frac{\text{Lợi nhuận gộp}}{\text{Doanh thu thuần}} \times 100$.
   * $\text{Lợi nhuận ròng} = \text{Lợi nhuận gộp} - \text{Chi phí hoạt động (Phiếu chi khác)}$.
   * Cho phép xem đa chiều: Theo ngày/tháng, theo từng hóa đơn, theo nhóm hàng/sản phẩm, theo khách hàng.

---

## 4. Thiết kế Cơ sở dữ liệu (Core Schema)

Thiết kế tách bạch giữa **Bảng chứng từ (Documents)** và **Bảng sổ cái (Ledgers)** giúp truy vấn báo cáo tức thời và dễ dàng đối soát sai lệch.

| Nhóm bảng | Tên bảng chính | Các trường trọng yếu |
| :--- | :--- | :--- |
| **Danh mục** | `Products`, `Categories`, `Units` | `Id`, `Sku`, `Barcode`, `Name`, `UnitId`, `DefaultSalePrice`, `CurrentAvgCost`, `CurrentStock`, `MinStock`, `IsActive`, `RowVersion` |
| **Đối tác** | `Partners` | `Id`, `Code`, `Name`, `PartnerType` (Customer / Supplier / Both), `Phone`, `Address`, `TaxCode`, `CurrentReceivable`, `CurrentPayable` |
| **Mua hàng** | `PurchaseInvoices`, `PurchaseInvoiceItems` | `Id`, `Code` (PN-YYYYMM-0001), `SupplierId`, `InvoiceDate`, `SubTotal`, `Discount`, `ExtraCost`, `TotalAmount`, `PaidAmount`, `Status` (Draft / Completed / Cancelled). Chi tiết: `ProductId`, `Quantity`, `UnitPrice`, `AllocatedCost`, `NetUnitCost` |
| **Bán hàng** | `SalesInvoices`, `SalesInvoiceItems` | `Id`, `Code` (HD-YYYYMM-0001), `CustomerId`, `InvoiceDate`, `DeliveryAddress`, `SubTotal`, `Discount`, `TotalAmount`, `PaidAmount`, `Status`. Chi tiết: `ProductId`, `Quantity`, `UnitPrice`, `DiscountAmount`, `UnitCostSnapshot`, `TotalLineAmount` |
| **Sổ quỹ** | `CashVouchers` | `Id`, `Code` (PT/PC), `VoucherType` (Receipt / Payment), `Category` (Thu nợ KH / Trả nợ NCC / Chi phí vận hành), `PartnerId`, `ReferenceInvoiceId`, `Amount`, `PaymentMethod` (Cash / BankTransfer), `VoucherDate` |
| **Sổ kho (Ledger)** | `InventoryTransactions` | `Id`, `ProductId`, `TransactionDate`, `RefType` (Purchase / Sale / CancelPurchase / CancelSale / Adjustment), `RefId`, `RefCode`, `QtyChange` (+/-), `UnitCost`, `TotalCostChange`, `BalanceQtyAfter`, `AvgCostAfter` |
| **Sổ công nợ** | `DebtTransactions` | `Id`, `PartnerId`, `DebtType` (Receivable / Payable), `TransactionDate`, `RefType`, `RefId`, `RefCode`, `AmountChange` (+/-), `BalanceAfter` |
| **Hệ thống** | `Users`, `Roles`, `SystemSettings`, `AuditLogs`, `PeriodLocks` | Quản lý tài khoản, phân quyền chi tiết (VD: Nhân viên bán hàng không được xem giá vốn & lợi nhuận), cấu hình máy in, ngày khóa sổ. |

---

## 5. Thiết kế Giao diện Phong cách KiotViet (UI/UX)

### Bố cục chuẩn KiotViet (Thương hiệu ứng dụng: **FinDesk**)
* **Tên ứng dụng & Nhận diện:** Hiển thị tên ứng dụng **FinDesk** trên tiêu đề cửa sổ Desktop, màn hình Đăng nhập, Top Bar và bộ cài đặt; giữ nguyên trải nghiệm thao tác nhanh, mật độ dữ liệu cao theo phong cách **KiotViet**.
* **Màu sắc chủ đạo:** Xanh dương KiotViet (`#0070F4` cho thanh điều hướng chính, `#0052CC` khi hover), nền sáng (`#F4F6F8`), bảng trắng độ tương phản cao, chữ đậm rõ ràng cho số tiền.
* **Thanh điều hướng 2 tầng (Top Navigation):**
  * Tầng trên (mỏng): Tên doanh nghiệp, trạng thái kết nối LAN (chấm xanh `LAN Online — 192.168.1.100`), nút chuyển nhanh **Màn hình Bán hàng**, thông báo, tài khoản.
  * Tầng chính (xanh dương): `Tổng quan` · `Hàng hóa` · `Giao dịch (Nhập hàng / Hóa đơn)` · `Đối tác (Khách hàng / NCC)` · `Sổ quỹ` · `Báo cáo` · `Thiết lập`.
* **Trang quản lý danh sách (Hàng hóa, Hóa đơn, Đối tác):**
  * **Cột trái (240px):** Bộ lọc tìm kiếm đa tiêu chí (theo thời gian, trạng thái, nhóm hàng, công nợ, người tạo).
  * **Khu vực chính:** Thanh công cụ (Thêm mới, Xuất Excel, Cột hiển thị) + Bảng dữ liệu hỗ trợ **Expandable Row** (bấm vào 1 dòng hóa đơn để mở rộng ngay tab Chi tiết hàng hóa, Lịch sử thanh toán và 2 nút in *Phiếu giao hàng* / *Phiếu tính tiền* mà không phải chuyển trang).
* **Màn hình Lập Hóa đơn Bán hàng / Nhập hàng tối ưu tốc độ:**
  * Thanh tìm kiếm sản phẩm (`F3`) hỗ trợ gõ không dấu, mã SKU hoặc quét mã vạch (Barcode Scanner).
  * Cột trái (70%): Giỏ hàng dạng bảng chỉnh sửa trực tiếp số lượng, đơn giá, chiết khấu, ghi chú từng dòng; hỗ trợ mở nhiều tab đơn hàng song song (tiếp nhiều khách cùng lúc).
  * Cột phải (30%): Chọn khách hàng (`F4`), hiển thị ngay công nợ cũ của khách, tổng tiền, tiền khách đưa, tiền thừa/ghi nợ tự động và cụm nút **Thanh toán & In 2 mẫu (`F9`)**.

---

## 6. Cấu trúc Thư mục Dự án (Clean Architecture)

~~~text
LanAccountingSuite/
├── src/
│   ├── Accounting.Domain/            # Entities, Enums, Domain Events, Giá vốn logic lõi
│   ├── Accounting.Application/       # Use Cases (CQRS/Services), DTOs, Validators, RecalculateCostEngine
│   ├── Accounting.Infrastructure/    # EF Core DbContext, PostgreSQL Migrations, Dapper Reports, Backup Service
│   ├── Accounting.Api/               # ASP.NET Core Web API, SignalR Hub, JWT Auth, Windows Service Host
│   ├── Accounting.DesktopShell/      # C# WPF + WebView2 Host, Native Print Bridge, LAN Config Dialog
│   └── accounting-web/               # React + TypeScript + Vite + Ant Design
│       ├── src/api/                  # Axios client, SignalR listener
│       ├── src/features/             # products, purchases, sales, cashbook, partners, reports, settings
│       ├── src/print-templates/      # DeliveryNoteTemplate.tsx, SalesInvoiceTemplate.tsx
│       └── src/bridge/               # Giao tiếp window.chrome.webview với C# DesktopShell
├── tests/
│   ├── Accounting.Domain.Tests/      # Unit test thuật toán Giá vốn, làm tròn, công nợ
│   └── Accounting.Integration.Tests/ # Test concurrency đa máy LAN, đối soát sổ cái
└── installer/                        # Script Inno Setup đóng gói ServerInstaller & ClientInstaller
~~~

---

## 7. Lộ trình Triển khai theo Giai đoạn (12 Tuần)

| Giai đoạn | Thời gian | Nội dung thực hiện | Tiêu chí nghiệm thu (Definition of Done) |
| :--- | :--- | :--- | :--- |
| **Giai đoạn 1: Nền tảng & Khung Hybrid LAN** | Tuần 1–2 | Dựng Solution Clean Architecture, PostgreSQL + EF Core Migration, JWT Auth & Phân quyền (Admin, Kế toán, Bán hàng), khung WPF + WebView2, kết nối JS <-> C# Bridge, Layout chuẩn KiotViet. | Chạy được App Desktop trên máy chủ và kết nối thành công từ ít nhất 1 máy trạm khác trong mạng LAN; phân quyền ẩn/hiện cột giá vốn hoạt động đúng. |
| **Giai đoạn 2: Quản lý Danh mục & Sổ quỹ cơ bản** | Tuần 3 | CRUD Hàng hóa, Nhóm hàng, Đơn vị tính, Khách hàng, Nhà cung cấp; nhập tồn đầu kỳ và công nợ đầu kỳ; Import/Export danh mục từ Excel. | Nhập được 1.000 mã hàng trong dưới 3 giây; tìm kiếm không dấu và quét barcode phản hồi dưới 150ms. |
| **Giai đoạn 3: Nhập hàng & Động cơ Giá vốn** | Tuần 4–5 | Màn hình lập Hóa đơn mua vào, phân bổ chi phí mua hàng, ghi Sổ kho (`InventoryTransactions`), ghi Công nợ phải trả, cài đặt thuật toán **Giá vốn bình quân gia quyền di động** và `RecalculateCostEngine`. | Pass 100% bộ Unit Test giá vốn: nhập nhiều lô giá khác nhau, bán xen kẽ, sửa/hủy hóa đơn quá khứ đều cho kết quả khớp tuyệt đối với bảng tính Excel mẫu. |
| **Giai đoạn 4: Bán hàng & Hệ thống In Kép (Dual Print)** | Tuần 6–7 | Màn hình Bán hàng đa tab kiểu KiotViet (phím tắt F3/F4/F9), khóa concurrency tránh bán vượt tồn trên LAN, thiết kế 2 mẫu in (`Phiếu giao hàng` không giá & `Phiếu tính tiền` đủ giá), tích hợp C# Silent Print chọn máy in riêng. | Bấm 1 nút in xuất ra đúng 2 mẫu theo máy in đã cấu hình; kiểm tra xác nhận Phiếu giao hàng không lộ bất kỳ thông tin giá hay công nợ nào. |
| **Giai đoạn 5: Công nợ, Sổ quỹ & Báo cáo Quản trị** | Tuần 8–10 | Phiếu thu/chi công nợ (gắn hóa đơn hoặc thu gộp), Báo cáo Công nợ phải thu/phải trả + Sổ chi tiết, Báo cáo Xuất–Nhập–Tồn + Thẻ kho, Báo cáo Lợi nhuận đa chiều, xuất toàn bộ báo cáo ra Excel chuẩn định dạng. | Đối soát tự động khớp 100%: Tổng XNT = Tổng thẻ kho; Tổng công nợ cuối kỳ = Đầu kỳ + Phát sinh; thời gian tải báo cáo 1 năm dữ liệu dưới 2 giây. |
| **Giai đoạn 6: Đóng gói LAN, Sao lưu & Kiểm thử tải** | Tuần 11–12 | Khóa sổ định kỳ, Audit Log, tự động sao lưu PostgreSQL (`pg_dump`) theo lịch + Restore 1 click, viết bộ cài đặt `ServerSetup.exe` và `ClientSetup.exe`, kiểm thử tải đa máy LAN và UAT thực tế. | Cài đặt mới trên máy Windows sạch mất dưới 10 phút; giả lập 5 máy trạm LAN đồng thời chốt hóa đơn không xảy ra sai lệch tồn kho hay deadlock. |

---

## 8. Vận hành, Bảo mật & Quản trị Rủi ro trên Mạng LAN

### 8.1. Kiểm soát đồng thời (Concurrency) trên mạng LAN
* Khi 2 máy trạm cùng chốt bán mã hàng A ở cùng một thời điểm, Backend áp dụng khóa theo `ProductId` (Pessimistic Lock `SELECT ... FOR UPDATE` trong PostgreSQL Transaction) để đảm bảo tồn kho và thứ tự thẻ kho luôn tuần tự, không bao giờ xảy ra Race Condition.
* Sử dụng **SignalR** đẩy thông báo cập nhật tồn kho tức thời tới các màn hình bán hàng đang mở trên các máy trạm khác.

### 8.2. Bảo mật & Phân quyền nội bộ
* **Phân quyền dữ liệu nhạy cảm:** Nhân viên bán hàng/kho chỉ thấy giá bán và số lượng tồn; **Backend loại bỏ hoàn toàn** các trường `AvgCost`, `UnitCostSnapshot`, `Profit` khỏi JSON trả về (không chỉ ẩn ở Frontend) để ngăn lộ giá vốn.
* **Mạng nội bộ an toàn:** Bộ cài Server tự động thêm rule Windows Firewall chỉ mở cổng API (`5000`) trong dải mạng nội bộ (`Private/Domain Network`), không mở ra Internet. Mật khẩu người dùng băm bằng `Argon2id` hoặc `BCrypt`.

### 8.3. Sao lưu & Khôi phục dữ liệu (Disaster Recovery)
* Tích hợp Background Service chạy `pg_dump` tự động vào cuối ngày (VD: 22:00) hoặc trước khi tắt máy chủ, nén `.zip` và lưu giữ luân phiên 30 ngày gần nhất.
* Cấu hình thư mục đồng bộ phụ (ổ đĩa thứ 2, NAS nội bộ, hoặc thư mục Google Drive/OneDrive trên máy chủ) để phòng ngừa rủi ro hỏng ổ cứng vật lý.

### 8.4. Chiến lược Kiểm thử trọng tâm
* **Kiểm thử kế toán (Accounting Invariants):** Viết bộ Automated Test xác minh sau mọi chuỗi giao dịch ngẫu nhiên (Mua -> Bán -> Trả tiền -> Hủy mua cũ -> Bán tiếp), các phương trình kế toán cơ bản luôn cân bằng tuyệt đối đến từng đồng.
* **Kiểm thử in ấn:** Thử nghiệm thực tế trên 3 khổ giấy phổ biến nhất tại doanh nghiệp Việt Nam là **A4**, **A5 ngang/dọc**, và **K80 (máy in hóa đơn nhiệt)** để đảm bảo không bị cắt chữ, vỡ bảng khi hóa đơn dài trên 20 dòng hàng.