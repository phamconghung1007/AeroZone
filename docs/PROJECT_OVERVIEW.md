# TÀI LIỆU TOÀN DIỆN DỰ ÁN HỆ THỐNG QUẢN LÝ SÂN CẦU LÔNG

## (BADMINTON COURT MANAGEMENT SYSTEM) — PHIÊN BẢN WEB (ASP.NET CORE)

> **Dự án**: Lập trình .NET & C# nâng cao  
> **Nền tảng**: .NET 8 (LTS) | ASP.NET Core 8 MVC (Razor Views) + SignalR | Microsoft SQL Server  
> **Kiến trúc**: Clean Layered Architecture (Domain / Application / Infrastructure / Web) | Cookie Authentication + RBAC | Generic Host Dependency Injection  
> **Quy mô**: Hệ thống quản lý chuỗi 3 chi nhánh (có thể được tạo thêm chi nhánh), 18 sân đấu (6 sân/chi nhánh trong seed), ma trận 36 slot/ngày, 4 vai trò người dùng (Admin, Manager, Staff, Customer). Nghiệp vụ sẽ được kiểm chứng bằng test theo yêu cầu; 213 test cũ chưa được cung cấp.  
> **Trạng thái tài liệu**: Tài liệu tổng quan và kế hoạch triển khai hệ thống **Web (ASP.NET Core)**. Đặc tả đầy đủ xem **SRS** (yêu cầu) và **SDS** (thiết kế) đi kèm.

---

> Baseline v2.1 đề xuất, 29/11/2026. Dự án greenfield theo giả định; chưa có mã nguồn/test cũ để xác minh. Các quyết định thay đổi nghiệp vụ trong DECISIONS.md cần chủ dự án duyệt trước khi triển khai. .NET 8 giữ vì PRN212, chỉ dùng demo/học tập; đã hết hỗ trợ 10/11/2026, production phải chuyển sang runtime được hỗ trợ.

## 📑 MỤC LỤC

1. [Giới Thiệu Tổng Quan](#1-giới-thiệu-tổng-quan)
2. [Ngăn Xếp Công Nghệ & Thư Viện (Tech Stack)](#2-ngăn-xếp-công-nghệ--thư-viện-tech-stack)
3. [Kiến Trúc Phần Mềm & Thiết Kế Hệ Thống](#3-kiến-trúc-phần-mềm--thiết-kế-hệ-thống)
4. [Thiết Kế Cơ Sở Dữ Liệu (Database Design & ERD)](#4-thiết-kế-cơ-sở-dữ-liệu-database-design--erd)
5. [Ma Trận Phân Quyền Vai Trò (RBAC Matrix)](#5-ma-trận-phân-quyền-vai-trò-rbac-matrix)
6. [Hệ Thống Quy Tắc Nghiệp Vụ Cốt Lõi (Business Rules BR-01 - BR-24)](#6-hệ-thống-quy-tắc-nghiệp-vụ-cốt-lõi-business-rules)
7. [Các Phân Hệ Chức Năng Chi Tiết](#7-các-phân-hệ-chức-năng-chi-tiết)
8. [Tài Khoản Mẫu & Dữ Liệu Khởi Tạo (Seed Data)](#8-tài-khoản-mẫu--dữ-liệu-khởi-tạo-seed-data)
9. [Hướng Dẫn Cài Đặt, Cấu Hình & Vận Hành](#9-hướng-dẫn-cài-đặt-cấu-hình--vận-hành)
10. [Kiểm Thử & Nghiệm Thu Chất Lượng (QA & Verification)](#10-kiểm-thử--nghiệm-thu-chất-lượng-qa--verification)
11. [Tài Liệu Liên Quan & Các Điểm Cần Chốt](#11-tài-liệu-liên-quan--các-điểm-cần-chốt)

---

## 1. GIỚI THIỆU TỔNG QUAN

### 1.1. Bối cảnh & Bài toán thực tế

Kinh doanh sân cầu lông hiện nay đòi hỏi việc tối ưu hóa hiệu suất sử dụng sân bãi trong các khung giờ cao điểm (Peak hours), quản lý lịch đặt sân chặt chẽ, chống trùng giờ, phân loại khách hàng và tự động hóa tính giá theo thời gian thực. Hệ thống **Badminton Court Management System** được xây dựng nhằm giải quyết toàn diện bài toán quản lý chuỗi cơ sở thể thao với độ chính xác tuyệt đối, hỗ trợ từ quản lý chi nhánh, nhân viên lễ tân vận hành ca trực, đến khách hàng tự đặt sân trực tuyến.

**Định hướng**: Hệ thống chạy trên một máy chủ duy nhất, truy cập bằng trình duyệt (kể cả điện thoại) cho cả nhân viên và khách hàng, đồng bộ lịch sân theo thời gian thực giữa các máy lễ tân, và giữ cơ sở dữ liệu trong mạng nội bộ.

### 1.2. Mục tiêu dự án

- **Vận hành thời gian thực**: Trực quan hóa lịch sân trên ma trận 36 slot (06:00 - 24:00) chia theo từng ô 30 phút.
- **Tính toán giá linh hoạt**: Tự động tính tiền theo khung giờ (Ngày thường vs Cuối tuần, Giờ vàng vs Giờ thường), tự động áp dụng chiết khấu hạng hội viên, tính cọc 30% làm tròn theo quy chuẩn ngân hàng.
- **Phòng chống xung đột lịch tuyệt đối**: Chặn đứng trùng lịch (Overlap), ngăn ngừa vi phạm khoảng trống 30 phút (Gap Rule), kiểm soát giao dịch đồng thời với mức cô lập `IsolationLevel.Serializable`.
- **Phân quyền đa cấp bảo mật cao**: Giới hạn phạm vi dữ liệu chi nhánh (Branch-scoping) đối với Quản lý cơ sở và Nhân viên; bảo vệ dữ liệu cá nhân khách hàng (Anti Cross-access) ở tầng Service.
- **Truy cập mọi thiết bị & đồng bộ thời gian thực**: Lễ tân, quản lý và khách hàng dùng chung một hệ thống qua trình duyệt; thay đổi lịch ở máy này xuất hiện ở máy khác trong ≤ 2 giây (SignalR).
- **Thanh toán chuyển khoản tự động**: Khách đặt online chọn chuyển khoản bằng mã VietQR; khi tiền về tài khoản chủ sân, hệ thống tự nhận thông báo từ nhà cung cấp (SePay, Casso, payOS… qua một interface chung), tự ghi nhận cọc và chuyển đơn sang `Confirmed` — không cần nhân viên đối chiếu.
- **Bảo mật cấp ứng dụng web**: Chống CSRF/XSS/IDOR, khóa tài khoản tạm khi đăng nhập sai, giới hạn tần suất, nhật ký hoạt động (audit) cho mọi hành động nhạy cảm.
- **Báo cáo kinh doanh đa chiều**: Trực quan hóa doanh thu, tỷ lệ lấp đầy sân (Occupancy Rate) và so sánh hiệu quả giữa các chi nhánh bằng biểu đồ hiện đại.

---

## 2. NGĂN XẾP CÔNG NGHỆ & THƯ VIỆN (TECH STACK)

> Phiên bản ghi `x` sẽ được chốt khi khởi tạo dự án (không dùng bản vừa phát hành dưới 2 tuần).

| Thành phần                          | Công nghệ / Thư viện                                                                                                                         | Phiên bản          | Vai trò & Mục đích sử dụng                                                                              |
| ----------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------- | ------------------ | ------------------------------------------------------------------------------------------------------- |
| **Runtime & SDK**                   | .NET (C#)                                                                                                                                    | **8.0 LTS**        | Nền tảng thực thi hiện đại, hiệu năng cao                                                               |
| **Web framework**                   | ASP.NET Core MVC (Razor Views)                                                                                                               | 8.0                | Render phía server, routing, model binding, filter, tích hợp xác thực/phân quyền                        |
| **Realtime**                        | ASP.NET Core SignalR                                                                                                                         | 8.0                | Đồng bộ lịch sân giữa các máy lễ tân trong ≤ 2 giây (có dự phòng polling)                               |
| **Giao diện người dùng**            | Bootstrap + Bootstrap Icons (tự host trong `wwwroot/lib`)                                                                                    | 5.3.x              | Responsive, Offcanvas, Modal, Toast, Grid                                                               |
| **Lưới lịch sân**                   | CSS Grid + JavaScript ES modules (không bundler)                                                                                             | –                  | Lưới 36 slot × N sân, sticky header, cuộn 2 chiều                                                       |
| **Biểu đồ thống kê**                | `Chart.js` (tự host)                                                                                                                         | 4.x                | Biểu đồ cột, đường, so sánh chi nhánh                                                                   |
| **Xác thực**                        | Cookie Authentication (`Microsoft.AspNetCore.Authentication.Cookies`)                                                                        | 8.0                | Phiên đăng nhập `HttpOnly`/`Secure`/`SameSite`, vô hiệu phiên bằng `SecurityStamp`                      |
| **Phân quyền**                      | Policy-based Authorization + `ICurrentUser` (phạm vi request)                                                                                | 8.0                | Người dùng hiện tại lấy từ claim của request; chính sách `Admin`, `ManagerUp`, `Operations`, `Customer` |
| **Chống tấn công web**              | Anti-forgery, CSP, Rate Limiting (`AddRateLimiter`), HSTS                                                                                    | 8.0                | CSRF, XSS, brute-force, tiêu đề bảo mật                                                                 |
| **ORM & Database Provider**         | `Microsoft.EntityFrameworkCore.SqlServer`                                                                                                    | `8.0.12`           | Code-First, Migrations, Fluent API, retry khi lỗi tạm thời                                              |
| **DbContext**                       | `AddDbContextFactory` + `AppDbContext` phạm vi request                                                                                       | `8.0.12`           | Service dùng factory; worker nền dùng factory                                                           |
| **Cơ sở dữ liệu**                   | Microsoft SQL Server                                                                                                                         | 2019 / 2022        | Giao dịch ACID, `Serializable`, khóa phạm vi chỉ mục                                                    |
| **Bảo mật & Mã hóa**                | `BCrypt.Net-Next`                                                                                                                            | `4.0.3`            | Băm mật khẩu (work factor ≥ 11)                                                                         |
| **Validation**                      | `FluentValidation`                                                                                                                           | 11.x               | Kiểm tra DTO dùng chung cho form và API                                                                 |
| **Hóa đơn & In ấn**                 | Trang HTML + CSS `@media print` (A5 / 80 mm); PDF tùy chọn: `QuestPDF`                                                                       | –                  | In bằng hộp thoại in của trình duyệt                                                                    |
| **Ghi log**                         | `Serilog.AspNetCore`                                                                                                                         | 8.x                | Log có cấu trúc, `CorrelationId`, che dữ liệu cá nhân                                                   |
| **Thanh toán chuyển khoản tự động** | Webhook nhà cung cấp thông báo biến động số dư (adapter đầu tiên: SePay) qua `IBankTransferProvider` + mã VietQR sinh tại server (`QRCoder`) | –                  | Khớp đơn bằng mã `PayRef`, chống trùng theo mã giao dịch, hàng đợi đối soát                             |
| **Tác vụ nền**                      | `BackgroundService` + `PeriodicTimer`                                                                                                        | 8.0                | Tự hủy đơn quá hạn cọc (BR-22), đánh dấu vắng mặt (BR-23)                                               |
| **Kiểm thử tự động**                | `xUnit` + `FluentAssertions`                                                                                                                 | `2.9.2` / `6.12.2` | Bộ test nghiệp vụ (213 test cũ nếu có) + test tích hợp, bảo mật                                                          |
| **Database Mocking**                | `Microsoft.EntityFrameworkCore.InMemory`                                                                                                     | `8.0.12`           | Chạy nhanh các test logic truy vấn                                                                      |
| **Kiểm thử tích hợp DB thật**       | `Testcontainers.MsSql`                                                                                                                       | 3.x/4.x            | Kiểm chứng đồng thời và mức cô lập `Serializable` (InMemory không kiểm được)                            |
| **Kiểm thử web**                    | `Microsoft.AspNetCore.Mvc.Testing` (`WebApplicationFactory`)                                                                                 | 8.0                | Ma trận phân quyền, IDOR, CSRF, header bảo mật                                                          |
| **Kiểm thử kiến trúc / E2E / tải**  | `NetArchTest`, `Playwright`, `k6`                                                                                                            | –                  | Quy tắc phụ thuộc; luồng chính trên trình duyệt; kiểm tải 50 người dùng                                 |
| **Đóng gói & CI**                   | Docker, GitHub Actions                                                                                                                       | –                  | Triển khai lặp lại được; build + test + quét lỗ hổng mỗi PR                                             |

---

## 3. KIẾN TRÚC PHẦN MỀM & THIẾT KẾ HỆ THỐNG

### 3.1. Mô hình Phân Tầng Chuẩn (Clean Layered Architecture)

Dự án gồm **4 project** và các project kiểm thử, đảm bảo **Separation of Concerns (SoC)** và **Single Responsibility Principle (SRP)**:

```
┌────────────────────────────────────────────────────────────┐
│ AeroZone.Web  (ASP.NET Core MVC)                      │
│  Controllers · ViewModels · Razor Views · wwwroot (JS/CSS)  │
│  Hubs (SignalR) · Workers · Authorization · Middleware      │
└──────────────────────────────▲─────────────────────────────┘
                               │ gọi interface
┌──────────────────────────────┴─────────────────────────────┐
│ AeroZone.Application                                  │
│  Interfaces (IBookingService…) · DTOs · Result<T>           │
│  Bộ luật thuần: PricingCalculator, GapRule, ScheduleMatrix  │
│  ICurrentUser · IClock · IAuditWriter · IBookingNotifier    │
└──────────────────────────────▲─────────────────────────────┘
                               │ implements
┌──────────────────────────────┴─────────────────────────────┐
│ AeroZone.Infrastructure                               │
│  AppDbContext · Fluent Configs · Migrations · Seeder        │
│  Triển khai Service (EF Core) · BCrypt · SMTP · Audit       │
└──────────────────────────────▲─────────────────────────────┘
                               │ SQL (Serializable, chỉ mục phạm vi)
┌──────────────────────────────┴─────────────────────────────┐
│ MICROSOFT SQL SERVER                                        │
└────────────────────────────────────────────────────────────┘
        AeroZone.Domain: Entities · Enums · Exceptions (không phụ thuộc gì)
```

**Quy tắc phụ thuộc** (được kiểm bằng test kiến trúc): `Domain` và `Application` không tham chiếu EF Core hay ASP.NET Core; controller không dùng `AppDbContext` trực tiếp; không gọi `DateTime.Now`.

### 3.2. Triển khai Dependency Injection & Generic Host

`Program.cs` (WebApplication, nền là Generic Host) đăng ký toàn bộ dịch vụ:

- **DbContext Factory**: `AddDbContextFactory<AppDbContext>(...)` cùng `EnableRetryOnFailure`; đăng ký thêm `AppDbContext` phạm vi request để service cũ chạy không cần sửa.
- **Scoped**: `ICurrentUser` (đọc claim của request hiện tại) và toàn bộ Service nghiệp vụ (`BookingService`, `PricingService`, `ReportService`, `BranchCourtService`, `UserService`, `PaymentService`, `CustomerService`, `FixedScheduleService`, `InvoiceService`, `AuthService`).
- **Singleton**: `IClock` (giờ Việt Nam), `IBookingNotifier` (SignalR), bộ đệm cấu hình.
- **Hosted**: `BookingMaintenanceWorker`.
- ⚠️ **Tuyệt đối không dùng Singleton để giữ "người dùng hiện tại"** (sẽ làm lộ phiên giữa các người dùng): dùng `ICurrentUser` phạm vi request, đọc từ claim của cookie.
- **Thứ tự middleware**: Forwarded headers → Exception handler → HSTS → HTTPS → Security headers → Static files → Logging → Routing → Rate limiter → Authentication → Authorization → Endpoints.

### 3.3. Các Mẫu Thiết Kế (Design Patterns) Nổi Bật

1. **MVC + ViewModel/DTO**: Controller nhận request, gọi Service, chuyển `Result<T>` thành view hoặc `ProblemDetails`; View không chứa logic nghiệp vụ. Tuyệt đối không dùng `alert()`/`confirm()` gốc của trình duyệt : xác nhận bằng modal, thông báo bằng toast.
2. **Result Pattern (`Result<T>`)**: Giữ nguyên (`IsSuccess`, `Data`, `Error{Code, Message}`); mã lỗi chuẩn hóa được ánh xạ sang HTTP 422/409/403/404.
3. **Post-Redirect-Get + AJAX có chọn lọc**: CRUD danh mục dùng form truyền thống; lưới lịch, xem trước giá, tìm khách dùng JSON endpoint.
4. **Strategy / Policy Pattern**: Giữ `PricingCalculator` và `ScheduleMatrix` là bộ luật thuần, dễ thay chính sách giá mà không ảnh hưởng luồng đặt sân.
5. **Ba lớp phân quyền**: ẩn menu → `[Authorize(Policy)]` → kiểm tra lại trong Service (`EnsureBranchAccess`, `ScopedTo`).
6. **Optimistic concurrency + Idempotency**: `RowVersion` cho `Booking`, `IdempotencyKey` cho `Payment` để chống ghi đè và gửi trùng.
7. **Notifier "chỉ báo có thay đổi"**: SignalR chỉ phát tín hiệu, client tự gọi lại API có kiểm quyền; không truyền dữ liệu cá nhân qua kênh realtime.

> Chi tiết kiến trúc, đồng thời, bảo mật và triển khai: xem **SDS** mục 3, 8, 9, 10, 14.

---

## 4. THIẾT KẾ CƠ SỞ DỮ LIỆU (DATABASE DESIGN & ERD)

### 4.1. Sơ đồ Quan Hệ Thực Thể (ERD)

```mermaid
erDiagram
    Branch ||--o{ Court : "sở hữu (1:N)"
    Branch ||--o{ AppUser : "quản lý nhân sự (1:N)"
    MembershipTier ||--o{ Customer : "xếp hạng (1:N)"
    AppUser ||--o| Customer : "liên kết tài khoản (1:1)"
    Court ||--o{ Booking : "được đặt (1:N)"
    Customer ||--o{ Booking : "thực hiện đặt (1:N)"
    FixedSchedule ||--o{ Booking : "sinh ra tự động (1:N)"
    Booking ||--o{ Payment : "phát sinh giao dịch (1:N)"
    Customer ||--o{ PointTransaction : "lịch sử tích điểm (1:N)"
    Booking ||--o{ PointTransaction : "cộng một lần, điều chỉnh nhiều lần"
    AppUser ||--o{ AuditLog : "thực hiện hành động (1:N)"
    Branch ||--o{ BankTransaction : "nhận tiền vào TK chi nhánh (1:N)"
    Booking ||--o{ BankTransaction : "khớp theo PayRef (1:N)"
    BankTransaction ||--o| Payment : "sinh ra khoản thu (1:1)"

    Branch {
        int Id PK
        string Name
        string Address
        string Phone
        bool IsActive
        DateTime CreatedAt
    }

    Court {
        int Id PK
        int BranchId FK
        string Name
        string CourtType
        bool IsActive
    }

    AppUser {
        int Id PK
        int BranchId FK "nullable"
        string Username UK
        string PasswordHash
        string FullName
        string Role "Admin, Manager, Staff, Customer"
        bool IsActive
        int FailedLoginCount ""
        DateTime LockoutEnd "nullable"
        DateTime LastLoginAt "nullable"
        bool MustChangePassword ""
        string SecurityStamp ""
        DateTime CreatedAt ""
    }

    Customer {
        int Id PK
        int UserId FK "nullable, UK"
        int MembershipTierId FK
        string FullName
        string PhoneNumber UK
        string Email
        int TotalPoints
        bool IsActive
    }

    MembershipTier {
        int Id PK
        string Name UK
        int MinPoints
        decimal DiscountPercent
        string Description
    }

    PriceRule {
        int Id PK
        string DayType "Weekday, Weekend"
        int StartMinute "0 - 1440"
        int EndMinute "0 - 1440"
        decimal PricePerHour
        bool IsActive
    }

    Booking {
        int Id PK
        string BookingCode UK
        int CourtId FK
        int CustomerId FK
        int FixedScheduleId FK "nullable"
        DateTime StartTime
        DateTime EndTime
        decimal OriginalAmount
        decimal DiscountPercent
        decimal FinalAmount
        decimal DepositAmount
        decimal PaidAmount
        string Status "Pending, Confirmed, CheckedIn, Completed, Cancelled, NoShow"
        string BookingType "Single, Fixed, WalkIn"
        string PayRef "nullable, UK, ma thanh toan CK"
        string Channel "Counter, Online, System"
        DateTime CreatedAt ""
        int CreatedByUserId FK "nullable"
        DateTime UpdatedAt "nullable"
        DateTime CancelledAt "nullable"
        string CancelReason "nullable"
        binary RowVersion ""
    }

    FixedSchedule {
        int Id PK
        int CourtId FK
        int CustomerId FK
        int DayOfWeek "1=Mon .. 0=Sun"
        TimeSpan StartTime
        TimeSpan EndTime
        DateTime StartDate
        DateTime EndDate
        bool IsActive
    }

    Payment {
        int Id PK
        int BookingId FK
        decimal Amount
        string PaymentMethod "Cash, BankTransfer"
        string PaymentType "Deposit, Final, Refund"
        DateTime PaymentTime
        string Notes
        int CreatedByUserId FK "nullable"
        long BankTransactionId FK "nullable"
        string IdempotencyKey "nullable, UK"
        string ReferenceCode "nullable"
    }

    PointTransaction {
        int Id PK
        int CustomerId FK
        int BookingId FK "nullable"
        int Points
        string Reason
        DateTime CreatedAt
    }

    SystemSetting {
        string Key PK
        string Value
        string Description
    }

    BankTransaction {
        long Id PK
        string Provider
        string ProviderTxnId "UK cung Provider"
        string ReferenceCode "ma tham chieu ngan hang"
        string AccountNumber
        decimal Amount
        string Content
        string Status "Received, Matched, Partial, Excess, NeedsReview, LateOrInvalid, Unmatched, Ignored, Resolved"
        int BranchId FK "nullable"
        int BookingId FK "nullable"
        DateTime ReceivedAt
        DateTime ProcessedAt "nullable"
    }

    AuditLog {
        long Id PK
        int UserId FK "nullable"
        string Username
        string Action
        string EntityType
        string EntityId
        string OldValues "nullable"
        string NewValues "nullable"
        string IpAddress
        string CorrelationId
        DateTime CreatedAt
    }
```

### 4.2. Danh mục Bảng Dữ Liệu Chi Tiết _(+ các bảng vận hành web ở mục 4.3)_

1. **`Branches`**: Lưu trữ 3 chi nhánh cơ sở thể thao (Cầu Giấy, Đống Đa, Thanh Xuân).
2. **`Courts`**: Danh sách 18 sân đấu thể thao tiêu chuẩn. Có ràng buộc duy nhất phức hợp `Unique(BranchId, Name)` cho phép cùng tên sân ở các chi nhánh khác nhau nhưng cấm trùng tên trong cùng một cơ sở.
3. **`Users`**: Danh khoản người dùng hệ thống với mật khẩu băm BCrypt. Khóa ngoại `BranchId` bắt buộc đối với `Manager` và `Staff`, phải là `NULL` đối với `Admin`.
4. **`Customers`**: Hồ sơ khách hàng với liên kết hạng hội viên, số điểm tích lũy và số điện thoại là duy nhất (`Unique(PhoneNumber)`). Hỗ trợ xóa mềm `IsActive = false` để bảo toàn lịch sử giao dịch.
5. **`MembershipTiers`**: Chính sách hạng thẻ thành viên (Đồng: 0 điểm - 0%, Bạc: 500 điểm - 5%, Vàng: 1.500 điểm - 10%).
6. **`PriceRules`**: Bảng giá dịch vụ theo khung giờ và loại ngày (`Weekday` / `Weekend`). Ràng buộc Check Constraint `StartMinute < EndMinute`.
7. **`Bookings`**: Thực thể trung tâm lưu trữ toàn bộ các lịch đặt sân, khung giờ chơi, mã đơn dạng `BK{yyyyMMdd}-{seq:D3}`, số tiền, tiền cọc và trạng thái vòng đời.
8. **`FixedSchedules`**: Cấu hình đặt lịch cố định hàng tuần cho khách hàng thân thiết.
9. **`Payments`**: Nhật ký giao dịch tài chính ghi nhận tiền đặt cọc (`Deposit`), thanh toán nốt (`Final`) và hoàn tiền (`Refund`).
10. **`PointTransactions`**: Nhật ký biến động điểm thưởng minh bạch của từng hội viên.
11. **`SystemSettings`**: 11 tham số cấu hình động toàn hệ thống (Tỷ lệ cọc 30%, thời lượng tối thiểu 60p, tối đa 240p, thời hạn chuyển cọc 2 giờ, chính sách hủy 24h, v.v.).

### 4.3. Các cột/bảng phục vụ vận hành web

Các cột/bảng dưới đây là một phần của lược đồ hiện hành (ERD ở mục 4.1).

| Đối tượng                         | Bổ sung                                                                                                                                                     | Lý do                                                                                             |
| --------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- |
| `Bookings`                        | `Channel`, `CreatedAt`, `CreatedByUserId`, `UpdatedAt`, `CancelledAt`, `CancelReason`, `RowVersion`                                                         | Tính hạn cọc 2 giờ (BR-22), khóa lạc quan khi nhiều người thao tác một đơn, truy vết              |
| `Users`                           | `FailedLoginCount`, `LockoutEnd`, `LastLoginAt`, `MustChangePassword`, `SecurityStamp`, `CreatedAt`                                                         | Khóa tạm sau 5 lần sai, buộc đổi mật khẩu, vô hiệu phiên khi khóa/đổi mật khẩu                    |
| `Payments`                        | `CreatedByUserId`, `IdempotencyKey` (duy nhất), `ReferenceCode`, `BankTransactionId`                                                                        | Chống thu tiền hai lần khi bấm đúp/F5, đối soát chuyển khoản                                      |
| `Branches`                        | `BankName`, `BankBin`, `BankAccountNumber`, `BankAccountName` (đều NULL = chưa bật chuyển khoản tự động)                                                    | Tài khoản nhận tiền theo từng chi nhánh, dùng dựng VietQR và nhận diện chi nhánh khi có thông báo |
| `Bookings` (thêm)                 | `PayRef` (duy nhất, có điều kiện)                                                                                                                           | Mã thanh toán đặt trong nội dung chuyển khoản để khớp đơn                                         |
| `BankTransactions` _(bảng mới)_   | Nhà cung cấp, mã giao dịch (duy nhất cùng nhà cung cấp), số tiền, nội dung, trạng thái đối soát, đơn/khoản thu liên quan                                    | Lưu **mọi** thông báo ngân hàng trước khi xử lý; chống trùng; hàng đợi đối soát                   |
| `AuditLogs` _(bảng mới)_          | Người, hành động, đối tượng, giá trị cũ/mới, IP, `CorrelationId`                                                                                            | Nhật ký hoạt động (lưu ≥ 12 tháng)                                                                |
| `DataProtectionKeys` _(bảng mới)_ | Khóa mã hóa cookie                                                                                                                                          | Không mất phiên đăng nhập khi khởi động lại/triển khai lại                                        |
| `SystemSettings`                  | `NoShowGraceMinutes`, `MaxPendingPerCustomer`, `LoginMaxAttempts`, `LoginLockoutMinutes`, `BankTransferGraceMinutes`                                        | BR-23, giới hạn đơn chờ cọc, khóa tài khoản, ân hạn chờ thông báo ngân hàng (BR-22/24)            |
| Chỉ mục                           | `IX_Bookings_Court_Start (CourtId, StartTime) INCLUDE (EndTime, Status)`; `UQ` có điều kiện cho `Payments.IdempotencyKey` và `PointTransactions(BookingId)` | Khóa phạm vi hẹp khi đặt sân `Serializable`; chống cộng điểm/thu tiền trùng                       |

> DDL đầy đủ và cấu hình Fluent API: xem **SDS** mục 5.

---

## 5. MA TRẬN PHÂN QUYỀN VAI TRÒ (RBAC MATRIX)

Hệ thống triển khai phân quyền **3 lớp**: (1) ẩn/hiện menu và nút trên giao diện web; (2) `[Authorize(Policy = …)]` trên từng controller/endpoint — **mặc định mọi endpoint yêu cầu đăng nhập**, trang công khai phải khai báo `[AllowAnonymous]`; (3) kiểm tra lại ở tầng Service (Business Logic Layer) với `ForbiddenException` và `UnauthorizedAccessException`. Lớp (2) và (3) là bắt buộc; lớp (1) chỉ phục vụ trải nghiệm:

|  STT   | Phân hệ / Chức năng nghiệp vụ                | Quản trị viên (`Admin`) | Quản lý cơ sở (`Manager`) |  Lễ tân (`Staff`)  | Khách hàng (`Customer`) | Cơ chế bảo vệ & Ràng buộc thực thi                                                                         |
| :----: | -------------------------------------------- | :---------------------: | :-----------------------: | :----------------: | :---------------------: | ---------------------------------------------------------------------------------------------------------- |
| **1**  | Quản lý Chi nhánh (CRUD)                     |     **Toàn quyền**      |          ❌ Chặn          |      ❌ Chặn       |         ❌ Chặn         | Chỉ Admin thao tác, kiểm tra chống trùng tên chi nhánh                                                     |
| **2**  | Quản lý Sân đấu (Court CRUD)                 |      Toàn hệ thống      |      Chỉ cơ sở mình       |      ❌ Chặn       |         ❌ Chặn         | Manager bị giới hạn cứng theo `ICurrentUser.BranchId` (claim từ cookie phiên), không tin tham số từ client |
| **3**  | Quản lý Nhân sự & Người dùng                 |      Toàn hệ thống      |   Chỉ Staff cơ sở mình    |      ❌ Chặn       |         ❌ Chặn         | Manager không thể tạo/sửa Admin hoặc Manager khác                                                          |
| **4**  | Cấu hình Bảng giá & BR-10                    |      **Độc quyền**      |          ❌ Chặn          |      ❌ Chặn       |         ❌ Chặn         | Admin kiểm soát giờ mở/đóng cửa và đơn giá giờ chơi                                                        |
| **5**  | Cấu hình Hạng thẻ Hội viên                   |      **Độc quyền**      |          ❌ Chặn          |      ❌ Chặn       |         ❌ Chặn         | Thiết lập ngưỡng điểm nâng hạng và % chiết khấu                                                            |
| **6**  | Lịch sân ma trận (Schedule)                  |      Xem mọi cơ sở      |      Chỉ cơ sở mình       |   Chỉ cơ sở mình   |         ❌ Chặn         | Staff/Manager khóa cứng chi nhánh; Admin có bộ chọn                                                        |
| **7**  | Đặt sân tại quầy / Trực tiếp                 |           Có            |            Có             | **Thao tác chính** |         ❌ Chặn         | Nhân viên chọn sân trên lịch và tạo đơn trực tiếp                                                          |
| **8**  | Khách vãng lai nhận sân nhanh                |           Có            |            Có             | **Thao tác chính** |         ❌ Chặn         | Tự động làm tròn mốc 30p, gán trạng thái `CheckedIn`                                                       |
| **9**  | Đặt lịch cố định 4 tuần                      |           Có            |            Có             | **Thao tác chính** |         ❌ Chặn         | Tự động sinh lịch 4 tuần, bỏ qua tuần bị xung đột                                                          |
| **10** | Duyệt đơn, Check-in, Hoàn tất                |           Có            |            Có             | **Thao tác chính** |         ❌ Chặn         | Quản lý vòng đời đơn đặt sân tại quầy lễ tân                                                               |
| **11** | Thu cọc, Thu tiền, In hóa đơn                |           Có            |            Có             | **Thao tác chính** |         ❌ Chặn         | Thanh toán đa phương thức, sinh hóa đơn HTML in được (A5 / 80 mm)                                          |
| **12** | Hủy đơn & Xét duyệt hoàn cọc                 |           Có            |            Có             |         Có         |  **Chỉ đơn của mình**   | Khách hàng hủy trước 24h: hoàn cọc; dưới 24h: mất cọc                                                      |
| **13** | Cổng Portal Khách hàng                       |          ❌ Ẩn          |           ❌ Ẩn           |       ❌ Ẩn        |     **Toàn quyền**      | Tìm sân trống, live preview giá, lịch sử, điểm thưởng                                                      |
| **14** | Báo cáo doanh thu & Thống kê                 |    Toàn hệ sinh thái    |      Chỉ cơ sở mình       |      ❌ Chặn       |         ❌ Chặn         | Admin so sánh 3 cơ sở; Manager xem riêng cơ sở mình                                                        |
| **15** | Cấu hình tham số hệ thống (`SystemSettings`) |      **Độc quyền**      |          ❌ Chặn          |      ❌ Chặn       |         ❌ Chặn         | Tỷ lệ cọc, thời lượng, hạn cọc, chính sách hủy…                                                            |
| **16** | Nhật ký hoạt động (Audit log)                |      **Độc quyền**      |          ❌ Chặn          |      ❌ Chặn       |         ❌ Chặn         | Xem/lọc theo người, hành động, thời gian                                                                   |
| **17** | Quản lý hồ sơ khách hàng                     |       Toàn quyền        |            Có             |         Có         |     Chỉ hồ sơ mình      | Xóa mềm (BR-21), SĐT duy nhất (BR-20)                                                                      |
| **18** | Đối soát giao dịch ngân hàng                 |      Toàn hệ thống      |      Chi nhánh mình       |      ❌ Chặn       |         ❌ Chặn         | Gán đơn thủ công, bỏ qua, đánh dấu đã hoàn tiền                                                            |
| **19** | Cấu hình tài khoản nhận tiền theo chi nhánh  |      **Độc quyền**      |          ❌ Chặn          |      ❌ Chặn       |         ❌ Chặn         | Ghi audit giá trị cũ/mới                                                                                   |

### 5.1. Cơ chế thực thi

- **Chính sách**: `Admin`, `ManagerUp` (Admin + Manager), `Operations` (Admin + Manager + Staff), `Customer`; `FallbackPolicy` = phải đăng nhập.
- **Chống IDOR**: mọi truy vấn đơn đều đi qua `ScopedTo(ICurrentUser)`; khách truy cập đơn của người khác nhận **404**; Cổng khách hàng không bao giờ nhận `customerId` từ client.
- **Branch-scoping**: Manager/Staff bị khóa chi nhánh ở server; đổi `branchId` trên URL bị bỏ qua hoặc trả 403; báo cáo của Manager luôn lọc theo chi nhánh của họ.
- **Phiên**: cookie `__Host-` `HttpOnly`/`Secure`/`SameSite=Lax`; vô hiệu trong ≤ 60 giây khi khóa tài khoản hoặc đổi mật khẩu (`SecurityStamp`).
- **Kiểm thử tự động**: `AuthorizationMatrixTests` đi qua mọi endpoint và bảng 19 dòng × 4 vai trò ở trên.

---

## 6. HỆ THỐNG QUY TẮC NGHIỆP VỤ CỐT LÕI (BUSINESS RULES)

### ⏱ Nhóm Quy Tắc Khung Giờ & Đặt Sân (BR-01 đến BR-06)

- **BR-01 (Giờ hoạt động & Mốc chuẩn :00/:30)**: Giờ hoạt động từ `06:00` đến `24:00` hàng ngày. Mọi lịch đặt bắt buộc phải có thời điểm bắt đầu và kết thúc tại phút `:00` hoặc `:30`, giây `= 0`.
- **BR-02 (Thời lượng đặt sân)**: Đọc từ cấu hình hệ thống: thời lượng tối thiểu là **60 phút (1 giờ)**, thời lượng tối đa là **240 phút (4 giờ)**.
- **BR-03 (Chống trùng lịch / Anti-overlap)**: Nghiêm cấm đặt sân trùng giờ trên cùng một sân đấu. Thuật toán phát hiện xung đột:
  $$\text{StartTime} < \text{Existing.EndTime} \quad \land \quad \text{Existing.StartTime} < \text{EndTime}$$
  _(Tự động loại bỏ các đơn ở trạng thái `Cancelled`)_.
- **BR-04 (Quy tắc khoảng trống 30 phút - Gap Rule)**: Tuyệt đối không cho phép để lại khoảng trống **đúng 30 phút** giữa các lịch đặt trên cùng một sân hoặc giữa lịch đặt với giờ mở cửa (06:00) / đóng cửa (24:00). Người dùng phải đặt nối tiếp sát giờ hoặc chừa lại từ 60 phút trở lên để sân không bị lãng phí ô trống không đủ thời lượng tối thiểu.
- **BR-05 (Chống đặt trong quá khứ & Khách vãng lai)**: Chặn đặt lùi thời gian đối với đơn đặt trước. Đối với khách vãng lai (Walk-in), hệ thống tự động làm tròn thời gian hiện tại xuống mốc 30 phút gần nhất (VD: 17:18 $\to$ 17:00) và nhận sân ngay.
- **BR-06 (An toàn giao dịch & Kiểm soát tương tranh)**: Giao dịch đặt sân được bọc trong giao dịch với mức cô lập `IsolationLevel.Serializable` trên SQL Server, kết hợp chỉ mục khóa phạm vi `(CourtId, StartTime)` và **tự động thử lại khi gặp deadlock** (SQL lỗi 1205); với thao tác đổi trạng thái đơn dùng `RowVersion` (bắt `DbUpdateConcurrencyException`). Nhờ đó hai khách không thể đặt cùng một ô sân dù gửi yêu cầu cùng một phần nghìn giây.

### 💰 Nhóm Quy Tắc Tính Giá & Thanh Toán (BR-07 đến BR-14)

- **BR-07 (Tính giá theo từng ô 30 phút)**: Khi khách đặt lịch vắt qua 2 hoặc nhiều khung giá (VD: 16:30 đến 18:30 với mốc 17:00 bắt đầu giờ vàng), hệ thống tự động chia lịch thành 4 block 30 phút riêng biệt, tính đơn giá theo quy tắc từng block và cộng dồn chính xác tuyệt đối.
- **BR-08 (Phân biệt loại ngày)**: Tự động phân loại Thứ 2 - Thứ 6 là Ngày thường (`DayType.Weekday`) và Thứ 7 - Chủ Nhật là Cuối tuần (`DayType.Weekend`).
- **BR-09 (Chiết khấu hạng hội viên)**: Giảm trực tiếp trên tổng tiền giờ trước khi tính cọc dựa trên hạng thẻ của khách: Hạng Đồng giảm 0%, Hạng Bạc giảm 5%, Hạng Vàng giảm 10%.
- **BR-10 (Ma trận bảng giá phủ kín & không chồng lấn)**: Các khung giá của cùng một loại ngày không được đè lên nhau và phải phủ kín liên tục từ `06:00` đến `24:00` (từ phút 360 đến 1440). Giao diện có thẻ huy hiệu cảnh báo xanh/đỏ thời gian thực.
- **BR-11 (Tiền đặt cọc & Làm tròn ngân hàng)**: Tiền cọc bằng 30% tổng tiền đơn sau chiết khấu, tự động làm tròn lên bội số 1.000 VNĐ gần nhất:
  $$\text{DepositAmount} = \lceil \text{FinalAmount} \times 30\% / 1000 \rceil \times 1000$$
- **BR-12 & BR-13 (Thanh toán & Thu nốt)**: Hỗ trợ tiền mặt và chuyển khoản (khách đặt online chuyển khoản được hệ thống tự ghi nhận – BR-24). Khi nộp cọc đơn chuyển sang `Confirmed`; khi thanh toán đủ toàn bộ số tiền còn thiếu lúc trả sân, đơn tự động chuyển sang `Completed`.
- **BR-14 (Chính sách hủy đơn & Hoàn cọc)**:
  - Hủy trước giờ chơi $\ge 24$ giờ: Tạo yêu cầu hoàn 100% số đã thu (tạo RefundRequest, chỉ ghi PaymentType.Refund sau thực trả).
  - Hủy trong vòng $< 24$ giờ: Hủy đơn và khách bị phạt mất toàn bộ tiền đặt cọc.

### 🌟 Nhóm Quy Tắc Hội Viên & Lịch Cố Định (BR-15 đến BR-21)

- **BR-15 & BR-16 (Tích điểm & Tự động nâng hạng)**: Khi đơn chuyển sang `Completed`, khách hàng được cộng điểm theo công thức:
  $$\text{Điểm thưởng} = \lfloor \text{Số tiền thực trả} / 10.000 \rfloor$$
  Hệ thống tự động kiểm tra tổng điểm tích lũy và nâng hạng ngay trong cùng một Transaction (VD: tích đủ 500 điểm tự động thăng lên Hạng Bạc). Mỗi đơn chỉ được cộng điểm **một lần** (chỉ mục duy nhất có điều kiện).
- **BR-17 (Quy tắc không cộng điểm khi Hủy/NoShow & Điều chỉnh điểm âm)**:
  - Các đơn đặt sân ở trạng thái Hủy (`Cancelled`) hoặc Vắng mặt (`NoShow`) **tuyệt đối không được cộng điểm thưởng** (điểm thưởng chỉ được ghi nhận duy nhất khi đơn hoàn tất `Completed` theo chuẩn BR-15).
  - Nếu đơn đặt sân đã được cộng điểm mà sau đó có điều chỉnh giảm giá trị hoặc hoàn trả, hệ thống sẽ tự động ghi nhận một bản ghi giao dịch điểm âm tương ứng trong `PointTransaction` để bảo đảm tính chính xác và không thất thoát quỹ điểm hội viên.
- **BR-18 (Sinh lịch cố định 4 tuần)**: Khi khách đăng ký lịch cố định, hệ thống tự động tạo booking cho 4 tuần kế tiếp, thẩm định toàn bộ BR-01..05 cho từng tuần.
- **BR-19 (Hủy lịch cố định)**: Khi hủy lịch cố định, tự động quét và hủy các booking tương lai chưa chơi, bảo toàn toàn bộ đơn trong quá khứ đã hoàn tất để đối soát kế toán.
- **BR-20 (Số điện thoại duy nhất)**: Mỗi khách hàng chỉ có duy nhất một số điện thoại trong hệ thống.
- **BR-21 (Xóa mềm hồ sơ)**: Nghiêm cấm xóa cứng khách hàng ra khỏi CSDL; chỉ chuyển trạng thái `IsActive = false` để giữ vững tính toàn vẹn khóa ngoại của các hóa đơn và điểm thưởng.

### Nhóm Quy Tắc Bổ Sung Cho Web (BR-22 đến BR-24)

- **BR-22 (Tự hủy đơn Online quá hạn cọc)**: Đơn `Pending` do khách đặt **online** mà sau `DepositDeadlineHours` (mặc định 2 giờ, cộng ân hạn `BankTransferGraceMinutes` = 10 phút để chờ thông báo từ ngân hàng) kể từ lúc tạo vẫn sẽ được tác vụ nền tự chuyển `Cancelled` (lý do "Quá hạn cọc") và giải phóng ô sân. Đơn đã cọc một phần được hủy khi hết HoldExpiresAt và tạo yêu cầu hoàn. _(Phạm vi áp dụng cho đơn tạo tại quầy: xem điểm cần chốt D-07.)_
- **BR-23 (Tự đánh dấu vắng mặt)**: Đơn `Confirmed` chưa check-in sau `StartTime + NoShowGraceMinutes` (mặc định 30 phút) chuyển `NoShow`, không hoàn cọc.
- **BR-24 (Ghi nhận chuyển khoản tự động)**: Với đơn đặt online chọn chuyển khoản, hệ thống khớp thông báo ngân hàng với đơn bằng mã `PayRef` trong nội dung. **Số tiền và đơn chỉ lấy từ thông báo đã xác thực của nhà cung cấp**, không bao giờ từ trình duyệt khách. Bảng quyết định:

  | Tình huống                                          | Kết quả                                                                                             |
  | --------------------------------------------------- | --------------------------------------------------------------------------------------------------- |
  | Đơn `Pending`, tổng thu ≥ cọc                       | Ghi `Payment(Deposit)` (tối đa đến `FinalAmount`), đơn `Confirmed`; phần vượt → `Excess` (hoàn tay) |
  | Đơn `Pending`, tổng thu < cọc                       | Ghi phần đã nhận, đơn vẫn `Pending`, hiển thị "còn thiếu"                                           |
  | Đơn đã `Confirmed`/`CheckedIn`                      | Không ghi gì, đưa vào hàng đợi "Cần xem lại" (chống thu hai lần)                                    |
  | Đơn `Cancelled`/`NoShow`/`Completed` (tiền về muộn) | Không hồi sinh đơn, đưa vào hàng đợi "Cần hoàn tiền"                                                |
  | Không có/không khớp `PayRef`                        | `Unmatched` — Manager/Admin gán tay                                                                 |
  | Tiền ra, sai tài khoản nhận                         | Bỏ qua                                                                                              |
  | Trùng mã giao dịch (webhook gửi lại)                | Bỏ qua, phản hồi thành công                                                                         |

  Hoàn cọc qua chuyển khoản **vẫn làm thủ công** (nhân viên chuyển tiền rồi ghi `Refund` kèm mã tham chiếu).

Các quy tắc bổ sung theo web (khóa tài khoản sau 5 lần sai, giới hạn 3 đơn `Pending`/khách, chống thu tiền trùng…) được mô tả trong **SRS** mục 4 và NFR-SEC.

---

## 7. CÁC PHÂN HỆ CHỨC NĂNG CHI TIẾT

### 7.1. Phân hệ Lịch Sân Ma Trận & Vận Hành Quầy Lễ Tân (Staff / Manager)

- **Ma trận lịch 36 khung thời gian $\times$ N Sân**: Lưới lịch trực quan dựng bằng **CSS Grid + JavaScript** (dữ liệu từ `/api/schedule`), cuộn 2 chiều, tiêu đề sân và cột giờ cố định (sticky), dùng được trên tablet; **đồng bộ realtime** giữa các máy lễ tân qua SignalR.
- **Nhận diện trạng thái qua màu sắc chuẩn (kèm nhãn chữ/biểu tượng để người mù màu vẫn phân biệt được)**:
  - 🟡 **Chờ duyệt (`Pending`)**: Màu cam hổ phách `#F59E0B`.
  - 🔵 **Đã duyệt / Đã cọc (`Confirmed`)**: Màu xanh dương `#2563EB`.
  - 🟢 **Đang chơi (`CheckedIn`)**: Màu xanh lá `#10B981`.
  - ⚪ **Hoàn tất (`Completed`)**: Màu xám hiện đại `#6B7280`.
  - 🔴 **Vắng mặt / Quá giờ (`NoShow`)**: Màu đỏ cảnh báo `#EF4444`.
- **Thao tác 1-Click trên lưới lịch**: Nhấp vào ô trống để mở ngay khung **Offcanvas** đặt sân; nhấp vào khối booking để mở khung thao tác nghiệp vụ (Duyệt, Check-in, Hủy, Thu tiền, In hóa đơn).
- **Xem trước giá thời gian thực (Live Pricing Preview)**: Tự động hiển thị đơn giá gốc, tiền chiết khấu hội viên và tiền cọc ngay khi chọn giờ chơi trên Form (gọi `/api/pricing/preview`, không ghi DB).

### 7.2. Phân hệ Cổng Thông Tin Khách Hàng (Customer Portal)

- **Tìm kiếm sân trống trực tuyến**: Khách hàng chọn cơ sở, ngày và khung giờ mong muốn $\to$ Hệ thống lọc tức thời các sân trống đáp ứng toàn bộ điều kiện không trùng lịch và không vi phạm khoảng trống 30 phút.
- **Đăng ký tài khoản khách hàng** tại `/account/register` (SĐT duy nhất, mật khẩu ≥ 8 ký tự gồm chữ và số).
- **Quản lý lịch sử đặt sân**: Theo dõi các đơn đã đặt, **chuyển khoản cọc bằng mã VietQR, hệ thống tự xác nhận khi tiền về** (kèm **đồng hồ đếm ngược 2 giờ**), hỗ trợ tự hủy đơn (hoàn cọc nếu trước 24h) hoặc đổi lịch chơi sang ngày khác.
- **Quản lý điểm thưởng & Hạng thẻ**: Xem huy hiệu hạng thẻ, % chiết khấu đang hưởng, thanh tiến trình thăng hạng (Progress Bar) và bảng chi tiết từng lượt cộng/trừ điểm.

### 7.3. Phân hệ Quản Trị Hệ Thống Toàn Diện (Admin)

- **Quản lý 3 Chi nhánh**: Danh sách, thêm mới, sửa địa chỉ, hotline, kích hoạt/tạm dừng.
- **Quản lý 18 Sân đấu**: Phân loại sân (Sân Tiêu Chuẩn, Sân VIP / Thi Đấu), cấu hình cơ sở sở hữu.
- **Quản lý Tài khoản & Phân quyền**: Cấp tài khoản mới cho Quản lý và Nhân viên, đổi mật khẩu an toàn, khóa tài khoản vi phạm.
- **Cấu hình Bảng giá & Hạng hội viên**: Thiết lập ma trận giá theo giờ, kiểm tra chuẩn phủ kín BR-10, cấu hình % giảm giá theo hạng.

### 7.4. Phân hệ Báo Cáo Kinh Doanh & Biểu Đồ Thống Kê (Admin & Manager)

- **4 Thẻ KPI Tổng Quan**: Tổng doanh thu thực tế, Tổng số lượt đặt sân, Tổng số giờ chơi và Tỷ lệ lấp đầy sân bình quân (Occupancy Rate).
- **Biểu đồ Chart.js** (kèm bảng dữ liệu cho trình đọc màn hình; xuất CSV):
  - Biểu đồ cột biểu diễn doanh thu biến thiên theo từng ngày.
  - Biểu đồ so sánh doanh thu và công suất cạnh nhau giữa 3 chi nhánh cơ sở (dành riêng cho Admin).
  - Biểu đồ tỷ lệ lấp đầy của các sân đấu có hiệu suất tốt nhất.
- **Báo cáo Top Khách Hàng**: Tự động tổng hợp danh sách các khách hàng có số lượt đặt sân nhiều nhất và đóng góp doanh thu lớn nhất.

### 7.5. Các Tính Năng Vận Hành Web

- **Thanh toán chuyển khoản tự động**: Xem mục 7.6.
- **Hóa đơn in từ trình duyệt**: Trang HTML in được khổ A5 hoặc biên lai 80 mm, nhãn "Tạm tính"/"Đã thanh toán"; in lại hiển thị dấu "BẢN IN LẠI".
- **Tác vụ nền**: Tự hủy đơn online quá hạn cọc (BR-22), tự đánh dấu vắng mặt (BR-23).
- **Nhật ký hoạt động (Audit)**: Admin xem/lọc mọi hành động tạo/sửa/hủy, thanh toán, đổi quyền, đăng nhập thất bại.
- **Chống ghi trùng**: Nút bị khóa sau khi bấm và request mang `IdempotencyKey` — bấm đúp không sinh hai khoản thu.
- **Đồng bộ nhiều người dùng**: Hai nhân viên cùng thao tác một đơn không ghi đè nhau (`RowVersion`); xung đột được báo bằng thông báo rõ ràng.
- **Kiểm tra sức khỏe & log**: `/health/live`, `/health/ready`, log có `CorrelationId`.

### 7.6. Thanh Toán Chuyển Khoản Tự Động (VietQR + Webhook)

**Luồng của khách**: chọn khung giờ → chọn **"Chuyển khoản ngân hàng"** (hoặc "Thanh toán cọc tại quầy") → trang thanh toán hiển thị **mã VietQR** (đúng số tiền cọc, nội dung = mã `PayRef`), thông tin tài khoản, nút sao chép, đồng hồ đếm ngược → khách quét bằng app ngân hàng → vài giây sau trang tự đổi sang **"Đã nhận cọc – đơn đã xác nhận"** (không cần tải lại trang), lưới lịch của lễ tân đổi màu theo thời gian thực.

**Cách hệ thống biết tiền đã về**: tài khoản ngân hàng của chi nhánh được liên kết với một nhà cung cấp thông báo biến động số dư (SePay, Casso, payOS…). Khi có tiền vào, nhà cung cấp gọi webhook `https://<tên-miền>/webhooks/bank/<nhà-cung-cấp>`; hệ thống xác thực khóa, **lưu giao dịch trước**, chống trùng theo mã giao dịch, khớp `PayRef`, ghi `Payment(Deposit, BankTransfer)` rồi chuyển đơn sang `Confirmed` (BR-24).

**Màn hình đối soát** `/manage/bank-transactions` (Admin; Manager chỉ chi nhánh mình): xử lý các giao dịch sai nội dung, chuyển thừa, tiền về muộn sau khi đơn đã hủy; mọi thao tác ghi audit.

**Điểm cần lưu ý**

- Tiền đi thẳng vào tài khoản chủ sân; hệ thống **không giữ tiền, không xử lý thẻ**, không tự hoàn tiền.
- Cần chọn nhà cung cấp, liên kết tài khoản ngân hàng và máy chủ phải **truy cập được từ Internet qua HTTPS** để nhận webhook.
- Webhook có thể bị lỡ → có tác vụ đối soát định kỳ 5 phút (nếu nhà cung cấp hỗ trợ) và gán thủ công.
- Chi tiết thiết kế: **SDS mục 18**; yêu cầu: **SRS mục 4.12** (FR-BNK-01…18, UC-32…35, BR-24, UAT-15…21).

---

## 8. TÀI KHOẢN MẪU & DỮ LIỆU KHỞI TẠO (SEED DATA)

Mật khẩu mặc định cho toàn bộ các tài khoản thử nghiệm là: `123456`

> ⚠️ **Chỉ dùng ở Development/Staging.** Ở Production hệ thống chỉ tạo **một** tài khoản Admin với mật khẩu lấy từ biến môi trường `SEED_ADMIN_PASSWORD` và bắt buộc đổi ở lần đăng nhập đầu; tuyệt đối không dùng mật khẩu mặc định (6 ký tự không đạt chính sách mật khẩu ≥ 8 ký tự).

| Tên đăng nhập | Vai trò (Role) | Họ và tên          | Cơ sở trực thuộc     | Hạng thẻ / Chiết khấu | Quyền hạn & Chức năng kiểm thử                                               |
| ------------- | -------------- | ------------------ | -------------------- | --------------------- | ---------------------------------------------------------------------------- |
| `admin`       | **Admin**      | Hệ Thống Admin     | _Toàn hệ thống_      | Quản trị tối cao      | Xem toàn bộ chi nhánh, quản lý bảng giá, hạng thẻ, báo cáo so sánh 3 cơ sở   |
| `manager1`    | **Manager**    | Nguyễn Văn Quản Lý | **Cơ sở Cầu Giấy**   | Quản lý cơ sở 1       | Chỉ quản lý sân và nhân viên Cơ sở Cầu Giấy, báo cáo doanh thu Cầu Giấy      |
| `manager2`    | **Manager**    | Trần Thị Quản Lý   | **Cơ sở Đống Đa**    | Quản lý cơ sở 2       | Chỉ quản lý sân và nhân viên Cơ sở Đống Đa, báo cáo doanh thu Đống Đa        |
| `manager3`    | **Manager**    | Lê Văn Quản Lý     | **Cơ sở Thanh Xuân** | Quản lý cơ sở 3       | Chỉ quản lý sân và nhân viên Cơ sở Thanh Xuân, báo cáo doanh thu Thanh Xuân  |
| `staff1_1`    | **Staff**      | Lê Thu Staff       | **Cơ sở Cầu Giấy**   | Nhân viên ca trực     | Vận hành lịch sân, đặt sân tại quầy, check-in, thu tiền, in hóa đơn Cầu Giấy |
| `staff1_2`    | **Staff**      | Hoàng Nam Staff    | **Cơ sở Cầu Giấy**   | Nhân viên ca trực     | Nhân viên trực ca 2 Cơ sở Cầu Giấy                                           |
| `staff2_1`    | **Staff**      | Vũ Minh Staff      | **Cơ sở Đống Đa**    | Nhân viên ca trực     | Vận hành lịch sân tại Cơ sở Đống Đa                                          |
| `staff3_1`    | **Staff**      | Bùi Hằng Staff     | **Cơ sở Thanh Xuân** | Nhân viên ca trực     | Vận hành lịch sân tại Cơ sở Thanh Xuân                                       |
| `customer1`   | **Customer**   | Nguyễn Văn An      | Khách hàng           | **Hạng Vàng (10%)**   | 1.600 điểm tích lũy: Cổng portal, đặt sân online nhận giảm 10%               |
| `customer2`   | **Customer**   | Trần Thị Bình      | Khách hàng           | **Hạng Bạc (5%)**     | 750 điểm tích lũy: Đặt sân online nhận giảm 5%                               |
| `customer3`   | **Customer**   | Lê Hoàng Cường     | Khách hàng           | **Hạng Đồng (0%)**    | 120 điểm tích lũy: Đặt sân online giá niêm yết                               |

> 📌 Bảng trên gồm **11 tài khoản** (1 Admin + 3 Manager + 4 Staff + 3 Customer); ngoài ra seeder tạo hồ sơ khách **"Khách lẻ"** dùng cho walk-in không nhập tên (bị loại khỏi báo cáo Top khách hàng).

---

## 9. HƯỚNG DẪN CÀI ĐẶT, CẤU HÌNH & VẬN HÀNH

### 9.1. Yêu cầu môi trường

- Hệ điều hành phát triển: Windows / Linux / macOS (không còn bắt buộc Windows).
- .NET SDK: **.NET 8.0 SDK** trở lên.
- CSDL: **Microsoft SQL Server 2019/2022** (Developer, Express, Standard) _hoặc_ container Docker `mcr.microsoft.com/mssql/server:2022-latest`.
- Docker: bắt buộc nếu chạy bộ test tích hợp (Testcontainers); tùy chọn khi chạy ứng dụng.
- Trình duyệt hiện đại (Chrome, Edge, Firefox, Safari – 2 phiên bản mới nhất).

### 9.2. Cấu hình chuỗi kết nối (Connection String)

**Không lưu chuỗi kết nối hay mật khẩu trong mã nguồn.** Khi phát triển dùng User Secrets:

```powershell
dotnet user-secrets init --project src/AeroZone.Web
dotnet user-secrets set "ConnectionStrings:Default" "Server=localhost;Database=AeroZoneDb;Trusted_Connection=True;TrustServerCertificate=True" --project src/AeroZone.Web
```

Môi trường Staging/Production dùng biến môi trường `ConnectionStrings__Default`. _(SQL Express: đổi `Server=localhost` thành `Server=.\SQLEXPRESS`. `TrustServerCertificate=True` chỉ dùng khi phát triển.)_

### 9.3. Khởi tạo Cơ sở Dữ liệu & Dữ liệu mẫu (Migrations & Seeder)

Cờ dòng lệnh, xử lý **trước khi** khởi động web server:

```powershell
# Development / Staging: áp dụng migration + nạp 3 chi nhánh, 18 sân, tài khoản mẫu, bảng giá, giao dịch mẫu
dotnet run --project src/AeroZone.Web -- --seed-only

# Production: chỉ nạp hạng thẻ, bảng giá, tham số hệ thống và MỘT tài khoản Admin.
# Bắt buộc có biến môi trường; không có thì lệnh dừng và báo lỗi.
$env:SEED_ADMIN_PASSWORD = "<mật-khẩu-mạnh>"
dotnet run --project src/AeroZone.Web --environment Production -- --seed-only
```

Ở Production, migration nên chạy bằng **migration bundle** với tài khoản SQL có quyền DDL riêng; ứng dụng chạy bằng tài khoản quyền tối thiểu (không DDL, không `DELETE` trên `Customers`, `Bookings`, `Payments`).

### 9.4. Kiểm thử tự động (Run Automated Tests)

```powershell
dotnet test                                   # toàn bộ (cần Docker cho nhóm IntegrationTests)
dotnet test tests/AeroZone.UnitTests    # test đơn vị nghiệp vụ (213 test), không cần Docker
```

### 9.5. Khởi chạy ứng dụng

```powershell
dotnet run --project src/AeroZone.Web
```

Mở địa chỉ HTTPS in ra ở console (ví dụ `https://localhost:5001`). Đăng nhập bằng một tài khoản mẫu ở [Mục 8](#8-tài-khoản-mẫu--dữ-liệu-khởi-tạo-seed-data): vai trò Admin/Manager/Staff vào `/ops/schedule`, Customer vào `/portal/search`. Khách mới có thể tự đăng ký tại `/account/register`.

### 9.6. Chạy bằng Docker (Staging / demo)

```powershell
docker compose up -d --build     # web + SQL Server; đặt SA_PASSWORD, APP_DB_PASSWORD trong file .env (không commit)
docker compose exec web dotnet AeroZone.Web.dll --seed-only
```

Phía trước cần reverse proxy (Nginx/IIS) cho TLS, HSTS và `X-Forwarded-*`. Container đặt `TZ=Asia/Ho_Chi_Minh`.

### 9.7. Cấu hình thanh toán chuyển khoản tự động

1. Đăng ký nhà cung cấp thông báo chuyển khoản và **liên kết tài khoản ngân hàng** từng chi nhánh theo hướng dẫn của họ (kiểm tra phí/điều khoản trước).
2. Khai báo webhook: URL `https://<tên-miền>/webhooks/bank/sepay`, xác thực bằng khóa API, bật gửi lại khi lỗi.
3. Đặt khóa bằng biến môi trường (không commit): `Payment__BankTransfer__WebhookApiKeys__0` (thêm `__1` khi xoay khóa), `Payment__BankTransfer__Provider`, `Payment__BankTransfer__Enabled`.
4. Admin nhập ngân hàng/số tài khoản/tên chủ tài khoản cho từng chi nhánh trong màn hình quản trị.
5. Thử trên **môi trường thử** của nhà cung cấp, rồi chuyển **số tiền nhỏ thật** và xác nhận đơn tự `Confirmed`; quét QR bằng ít nhất 3 app ngân hàng.
6. Phát triển cục bộ: dùng đường hầm HTTPS, hoặc endpoint mô phỏng `POST /dev/bank/simulate` (chỉ có ở Development).
7. Hằng ngày: đối chiếu hàng đợi đối soát và sao kê ngân hàng.

### 9.8. Vận hành

- **Kiểm tra sức khỏe**: `/health/live`, `/health/ready` (kiểm tra DB).
- **Log**: Serilog (console JSON + file xoay vòng, giữ 30 ngày); mọi lỗi 500 hiển thị `CorrelationId` để tra log.
- **Sao lưu**: full hằng đêm + log giao dịch mỗi 15 phút; kiểm thử khôi phục mỗi quý.
- **Tác vụ nền**: `Workers:Enabled=true` ở đúng một instance.

---

## 10. KIỂM THỬ & NGHIỆM THU CHẤT LƯỢNG (QA & VERIFICATION)

### 10.1. Chiến Lược Kiểm Thử Tự Động

- **Mục tiêu**: bộ **test nghiệp vụ (213 test cũ nếu có)** nghiệp vụ (100% Passed, 0 Failed, 0 Skipped) đặt trong `AeroZone.UnitTests`, **phải xanh toàn bộ test hiện có trước khi bắt đầu xây giao diện web** (Sprint 0).
- **Phạm vi kiểm thử bao phủ**:
  - `RolePermissionMatrixTests`: 11 bài kiểm thử tích hợp E2E xác thực ma trận phân quyền theo vai trò (mở rộng thành `AuthorizationMatrixTests`: 19 chức năng × 4 vai trò qua `WebApplicationFactory`).
  - `ChecklistAuditTests`: Kiểm toán mã nguồn bằng Reflection, chứng minh **không dùng `alert()`/`Html.Raw` với dữ liệu người dùng** (kiểm bằng `ArchitectureTests`) và **triệt tiêu hoàn toàn lỗi N+1 queries** qua Eager Loading.
  - `BookingServiceTests` & `PricingAndTierServiceTests`: Kiểm chứng toàn bộ các trường hợp nghiệp vụ: trùng giờ (BR-03), khoảng trống 30 phút (BR-04), vắt qua 2 khung giá (BR-07), cuối tuần (BR-08), giảm giá hội viên (BR-09), làm tròn cọc (BR-11), hủy hoàn cọc (BR-14).
  - `CustomerAccessSecurityTests`: Kiểm chứng chặn đứng truy cập chéo dữ liệu của khách hàng khác tại tầng Service.
  - `ReportServiceTests`: Kiểm chứng số liệu thống kê doanh thu, tỷ lệ lấp đầy sân khớp 100% khi đối soát trực tiếp bằng script SQL độc lập.
  - **Kiểm thử tích hợp, bảo mật, đồng thời**: `ConcurrencyTests` (50/1.000 yêu cầu song song trên SQL Server thật qua Testcontainers, kỳ vọng đúng 1 đơn thành công và 0 cặp đơn chồng lấn), `AuthorizationMatrixTests` (mọi endpoint có chính sách tường minh; ma trận 19 chức năng × 4 vai trò qua `WebApplicationFactory`), `IdorTests` (khách A truy cập đơn khách B → 404; Manager đổi `branchId`), `LockoutTests`, `IdempotencyTests`, `WorkerTests` (BR-22/BR-23, chạy hai lần không đổi kết quả), `BankReconciliationTests` (7 tình huống BR-24; cùng một giao dịch gửi 20 lần song song → đúng một khoản thu; giao dịch xử lý dở được quét lại), `PayRefTests`, `VietQrTests`, `BankWebhookSecurityTests` (sai khóa → 401, quá 64 KB → 413), `ArchitectureTests`, kiểm thử header bảo mật/CSRF/rate limit và E2E Playwright.

> ⚠️ **Lưu ý**: EF InMemory không hỗ trợ giao dịch/mức cô lập thật nên không chứng minh được BR-06; vì vậy có thêm test đồng thời trên SQL Server thật (Testcontainers).

### 10.2. Lệnh Tự Động Nghiệm Thu 1-Click Trên Máy Mới (DoD Final Verification)

Chỉ cần chạy lệnh sau để ứng dụng tự động kiểm tra tính toàn vẹn của CSDL, cấu hình và in báo cáo kết quả đạt chuẩn 10/10 tiêu chí:

```powershell
dotnet run --project src/AeroZone.Web -- --verify
```

_(Cờ `--verify-day10` cũ vẫn được giữ làm bí danh tương thích.)_ Lệnh kiểm tra thêm: bảng giá phủ kín cả hai loại ngày, không tồn tại hai đơn chồng lấn, `PaidAmount` khớp tổng `Payments`, mỗi đơn `Completed` có đúng một bản ghi cộng điểm, không còn tài khoản mật khẩu mặc định ở Production; trả mã thoát ≠ 0 khi thất bại để CI dừng.

---

## 11. TÀI LIỆU LIÊN QUAN & CÁC ĐIỂM CẦN CHỐT

### 11.1. Tài liệu đi kèm

| Tài liệu                                                        | Nội dung                                                                                                                                                                |
| --------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **SRS** – _Đặc tả yêu cầu hệ thống Quản lý Sân Cầu Lông (Web)_  | Use case, yêu cầu chức năng, quy tắc nghiệp vụ BR-01…BR-24, yêu cầu phi chức năng, RBAC, truy vết, kịch bản UAT, danh mục lỗi                                           |
| **SDS** – _Đặc tả thiết kế hệ thống Quản lý Sân Cầu Lông (Web)_ | Quyết định kiến trúc, lược đồ dữ liệu, thiết kế service, lưới lịch, bảo mật, đồng thời, thanh toán chuyển khoản tự động, báo cáo, triển khai, kiểm thử, kế hoạch sprint |

### 11.2. Các điểm cần chốt trước khi bắt đầu

| Mã   | Nội dung                                                                                        | Mặc định đề xuất                                         |
| ---- | ----------------------------------------------------------------------------------------------- | -------------------------------------------------------- |
| D-01 | Nhà cung cấp thông báo chuyển khoản (SePay, Casso, payOS…), phí và điều kiện liên kết tài khoản | Thiết kế theo interface để đổi được; chốt trước Sprint 4 |
| D-02 | Tài khoản nhận tiền riêng từng chi nhánh hay dùng chung                                         | Riêng từng chi nhánh                                     |
| D-03 | Chính sách xử lý tiền thừa/tiền về muộn                                                         | Manager hoàn thủ công trong ngày làm việc kế tiếp        |
| D-04 | Định nghĩa "doanh thu" trong báo cáo                                                            | Theo tiền thực thu (Deposit + Final − Refund)            |
| D-05 | Quy tắc đổi lịch chơi                                                                           | Cùng thời lượng, còn ≥ 24 giờ, định giá lại (SRS UC-21)  |
| D-06 | Hạng thẻ có tự hạ khi bị trừ điểm không                                                         | Không hạ                                                 |
| D-07 | Phạm vi BR-22 với đơn đặt tại quầy                                                              | Chỉ đơn Online                                           |
| D-08 | Danh sách đủ 11 tham số `SystemSettings`                                                        | Theo seeder; thêm các khóa nêu trong SDS mục 5           |

---

_Tài liệu tổng quan và kế hoạch triển khai hệ thống Web Badminton Court Management System. Khi mã nguồn thực tế khác tài liệu, cần thống nhất lại và cập nhật tài liệu._

## 12. Baseline AeroZone v2.1
- SRS phụ lục B và DECISIONS.md mô tả các thay đổi đề xuất; SDS mục 19 và DATABASE_DESIGN.md mô tả thiết kế tương ứng. Các ví dụ ERD/BR cũ trong tài liệu tổng quan chỉ là bối cảnh, không được dùng thay schema mục tiêu.
- 3 chi nhánh x 6 sân, 11 tài khoản mẫu + khách lẻ. Không giới hạn số chi nhánh/sân.
- Hoàn tiền tách RefundRequest và Payment thực trả; cọc thiếu hết hạn giải phóng sân; lưu snapshot giá; hoàn tất đơn đã trả đủ không tạo Payment 0; chỉnh điểm theo tổng ròng.
- PayRef AZ + 8 ký tự, tài khoản nhận riêng; fake provider trước SePay thật.
- 17 bảng mục tiêu; 11 tham số (10 gốc + MinOnlineLeadMinutes).
- ROADMAP.md: 30 ngày mục tiêu RC, 51–59 người-ngày ước lượng gốc. Repo greenfield, không tự nhận đã có test hoặc code chạy.
