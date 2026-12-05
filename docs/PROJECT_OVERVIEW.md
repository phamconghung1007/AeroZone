# AeroZone — TÀI LIỆU TỔNG QUAN DỰ ÁN v2.3

## (BADMINTON COURT MANAGEMENT SYSTEM) — PHIÊN BẢN WEB (ASP.NET CORE)

> **Dự án**: AeroZone · PRN212 · Lập trình .NET & C# nâng cao\
> **Nền tảng**: .NET 8 (demo PRN212, hết hỗ trợ) | ASP.NET Core 8 MVC (Razor Views) + SignalR | Microsoft SQL Server\
> **Kiến trúc**: Clean Layered Architecture (Domain / Application / Infrastructure / Web) | Cookie Authentication + RBAC | Generic Host Dependency Injection\
> **Quy mô**: Hệ thống quản lý chuỗi 3 chi nhánh (có thể được tạo thêm chi nhánh), 18 sân đấu (6 sân/chi nhánh trong seed), ma trận 36 slot/ngày, 4 vai trò người dùng (Admin, Manager, Staff, Customer). Nghiệp vụ sẽ được kiểm chứng bằng test theo yêu cầu; AZ-002 báo cáo 33 test đạt, không có test legacy được xác minh.\
> **Trạng thái tài liệu**: Tài liệu tổng quan và kế hoạch triển khai hệ thống **Web (ASP.NET Core)**. Đặc tả đầy đủ xem **SRS** (yêu cầu) và **SDS** (thiết kế) đi kèm.

---

> Baseline v2.3 gồm D-01–D-22 và D-17a/D-17b, được duyệt ngày 30/11/2026 theo DECISIONS.md. AZ-003 v2.2.1 đã nghiệm thu tại `499a1bc`. AZ-003.5 cập nhật đặc tả và mapping offline. .NET 8 chỉ dùng PRN212/demo cô lập.

## 📑 MỤC LỤC

1. [Giới Thiệu Tổng Quan](#1-giới-thiệu-tổng-quan)
2. [Ngăn Xếp Công Nghệ & Thư Viện (Tech Stack)](#2-ngăn-xếp-công-nghệ--thư-viện-tech-stack)
3. [Kiến Trúc Phần Mềm & Thiết Kế Hệ Thống](#3-kiến-trúc-phần-mềm--thiết-kế-hệ-thống)
4. [Thiết Kế Cơ Sở Dữ Liệu (Database Design & ERD)](#4-thiết-kế-cơ-sở-dữ-liệu-database-design--erd)
5. [Ma Trận Phân Quyền Vai Trò (RBAC Matrix)](#5-ma-trận-phân-quyền-vai-trò-rbac-matrix)
6. [Hệ Thống Quy Tắc Nghiệp Vụ Cốt Lõi (Business Rules BR-01–BR-29)](#6-hệ-thống-quy-tắc-nghiệp-vụ-cốt-lõi-business-rules)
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
| **Runtime & SDK**                   | .NET (C#)                                                                                                                                    | **8.0 / SDK 8.0.424**        | Nền tảng thực thi hiện đại, hiệu năng cao                                                               |
| **Web framework**                   | ASP.NET Core MVC (Razor Views)                                                                                                               | 8.0                | Render phía server, routing, model binding, filter, tích hợp xác thực/phân quyền                        |
| **Realtime**                        | ASP.NET Core SignalR                                                                                                                         | 8.0                | Đồng bộ lịch sân giữa các máy lễ tân trong ≤ 2 giây (có dự phòng polling)                               |
| **Giao diện người dùng**            | Bootstrap + Bootstrap Icons (tự host trong `wwwroot/lib`)                                                                                    | 5.3.x              | Responsive, Offcanvas, Modal, Toast, Grid                                                               |
| **Lưới lịch sân**                   | CSS Grid + JavaScript ES modules (không bundler)                                                                                             | –                  | Lưới 36 slot × N sân, sticky header, cuộn 2 chiều                                                       |
| **Biểu đồ thống kê**                | `Chart.js` (tự host)                                                                                                                         | 4.x                | Biểu đồ cột, đường, so sánh chi nhánh                                                                   |
| **Xác thực**                        | Cookie Authentication (`Microsoft.AspNetCore.Authentication.Cookies`)                                                                        | 8.0                | Phiên đăng nhập `HttpOnly`/`Secure`/`SameSite`, vô hiệu phiên bằng `SecurityStamp`                      |
| **Phân quyền**                      | Policy-based Authorization + `ICurrentUser` (phạm vi request)                                                                                | 8.0                | Người dùng hiện tại lấy từ claim của request; chính sách `Admin`, `ManagerUp`, `Operations`, `Customer` |
| **Chống tấn công web**              | Anti-forgery, CSP, Rate Limiting (`AddRateLimiter`), HSTS                                                                                    | 8.0                | CSRF, XSS, brute-force, tiêu đề bảo mật                                                                 |
| **ORM & Database Provider**         | `Microsoft.EntityFrameworkCore.SqlServer`                                                                                                    | `8.0.30`           | Code-First, Migrations, Fluent API, retry khi lỗi tạm thời                                              |
| **DbContext**                       | `AddDbContextFactory` + `AppDbContext` phạm vi request                                                                                       | `8.0.30`           | Service dùng factory; worker nền dùng factory                                                           |
| **Cơ sở dữ liệu**                   | Microsoft SQL Server                                                                                                                         | 2019 / 2022        | Giao dịch ACID, `Serializable`, khóa phạm vi chỉ mục                                                    |
| **Bảo mật & Mã hóa**                | `BCrypt.Net-Next`                                                                                                                            | `4.0.3`            | Băm mật khẩu (work factor ≥ 11)                                                                         |
| **Validation**                      | `FluentValidation`                                                                                                                           | 11.x               | Kiểm tra DTO dùng chung cho form và API                                                                 |
| **Hóa đơn & In ấn**                 | Trang HTML + CSS `@media print` (A5 / 80 mm); PDF tùy chọn: `QuestPDF`                                                                       | –                  | In bằng hộp thoại in của trình duyệt                                                                    |
| **Ghi log**                         | `Serilog.AspNetCore`                                                                                                                         | 8.x                | Log có cấu trúc, `CorrelationId`, che dữ liệu cá nhân                                                   |
| **Thanh toán chuyển khoản tự động** | Webhook nhà cung cấp thông báo biến động số dư (fake trước, SePay ứng viên sau xác minh) qua `IBankTransferProvider` + mã VietQR sinh tại server (`QRCoder`) | –                  | Khớp đơn bằng mã `PayRef`, chống trùng theo mã giao dịch, hàng đợi đối soát                             |
| **Tác vụ nền**                      | `BackgroundService` + `PeriodicTimer`                                                                                                        | 8.0                | Tự hủy đơn quá hạn cọc (BR-22), đánh dấu vắng mặt (BR-23)                                               |
| **Kiểm thử tự động**                | `xUnit` + `FluentAssertions`                                                                                                                 | `2.9.2` / `6.12.2` | Bộ test nghiệp vụ (test theo RTM) + test tích hợp, bảo mật                                                          |
| **Database Mocking**                | `Microsoft.EntityFrameworkCore.InMemory`                                                                                                     | `8.0.30`           | Chạy nhanh các test logic truy vấn                                                                      |
| **Kiểm thử tích hợp DB thật**       | `Testcontainers.MsSql`                                                                                                                       | 3.x/4.x            | Kiểm chứng đồng thời và mức cô lập `Serializable` (InMemory không kiểm được)                            |
| **Kiểm thử web**                    | `Microsoft.AspNetCore.Mvc.Testing` (`WebApplicationFactory`)                                                                                 | 8.0                | Ma trận phân quyền, IDOR, CSRF, header bảo mật                                                          |
| **Kiểm thử kiến trúc / E2E / tải**  | `NetArchTest`, `Playwright`, `k6`                                                                                                            | –                  | Quy tắc phụ thuộc; luồng chính trên trình duyệt; kiểm tải 50 người dùng                                 |
| **Đóng gói & CI**                   | Docker, GitHub Actions                                                                                                                       | –                  | Triển khai lặp lại được; build + test + quét lỗ hổng mỗi push main/PR nếu có                                             |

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
│  Triển khai Service (EF Core) · BCrypt · Email/SMS · Audit       │
└──────────────────────────────▲─────────────────────────────┘
                               │ SQL (Serializable, chỉ mục phạm vi)
┌──────────────────────────────┴─────────────────────────────┐
│ MICROSOFT SQL SERVER                                        │
└────────────────────────────────────────────────────────────┘
        AeroZone.Domain: Entities · Enums · Exceptions (không phụ thuộc gì)
```

**Quy tắc phụ thuộc** (được kiểm bằng test kiến trúc): `Domain` và `Application` không tham chiếu EF Core hay ASP.NET Core; controller không dùng `AppDbContext` trực tiếp; không gọi `DateTime.Now`. D-17a cho phép Infrastructure dùng gói EF Data Protection chính thức để map entity khóa Microsoft trong AppDbContext duy nhất; AZ-003 kiểm offline, cấu hình lưu khóa DB và mã hóa at rest ở mốc sau.

### 3.2. Triển khai Dependency Injection & Generic Host

`Program.cs` (WebApplication, nền là Generic Host) đăng ký toàn bộ dịch vụ:

- **DbContext Factory**: `AddDbContextFactory<AppDbContext>(...)` cùng `EnableRetryOnFailure`; đăng ký thêm `AppDbContext` phạm vi request để service cũ chạy không cần sửa.
- **Scoped**: `ICurrentUser` (đọc claim của request hiện tại) và toàn bộ Service nghiệp vụ (`BookingService`, `PricingService`, `ReportService`, `BranchCourtService`, `UserService`, `PaymentService`, `CustomerService`, `FixedScheduleService`, `InvoiceService`, `AuthService`).
- **Singleton**: `IClock` (giờ Việt Nam), `IBookingNotifier` (SignalR), bộ đệm cấu hình.
- **Hosted**: `BookingMaintenanceWorker`.
- ⚠️ **Tuyệt đối không dùng Singleton để giữ "người dùng hiện tại"** (sẽ làm lộ phiên giữa các người dùng): dùng `ICurrentUser` phạm vi request, đọc từ claim của cookie.
- **Thứ tự middleware**: Forwarded headers → Exception handler → HSTS → HTTPS → Security headers → Static files → Logging → Routing → Authentication → Rate limiter → Authorization → Endpoints.

### 3.3. Các Mẫu Thiết Kế (Design Patterns) Nổi Bật

1. **MVC + ViewModel/DTO**: Controller nhận request, gọi Service, chuyển `Result<T>` thành view hoặc `ProblemDetails`; View không chứa logic nghiệp vụ. Tuyệt đối không dùng `alert()`/`confirm()` gốc của trình duyệt : xác nhận bằng modal, thông báo bằng toast.
2. **Result Pattern (`Result<T>`)**: Giữ nguyên (`IsSuccess`, `Data`, `Error{Code, Message}`); mã lỗi chuẩn hóa được ánh xạ sang HTTP 422/409/403/404.
3. **Post-Redirect-Get + AJAX có chọn lọc**: CRUD danh mục dùng form truyền thống; lưới lịch, xem trước giá, tìm khách dùng JSON endpoint.
4. **Strategy / Policy Pattern**: Giữ `PricingCalculator` và `ScheduleMatrix` là bộ luật thuần, dễ thay chính sách giá mà không ảnh hưởng luồng đặt sân.
5. **Ba lớp phân quyền**: ẩn menu → `[Authorize(Policy)]` → kiểm tra lại trong Service (`EnsureBranchAccess`, `ScopedTo`).
6. **Optimistic concurrency + Idempotency**: `RowVersion` chống ghi đè; receipt trong `AuditLogs` theo actor, operation, key và payload hash chống gửi trùng.
7. **Notifier "chỉ báo có thay đổi"**: SignalR chỉ phát tín hiệu, client tự gọi lại API có kiểm quyền; không truyền dữ liệu cá nhân qua kênh realtime.

> Chi tiết kiến trúc, đồng thời, bảo mật và triển khai: xem **SDS** mục 3, 8, 9, 10, 14.

---

## 4. THIẾT KẾ CƠ SỞ DỮ LIỆU (DATABASE DESIGN & ERD)
### 4.1. ERD
Xem [DATABASE_DESIGN.md](DATABASE_DESIGN.md) §4. Không duy trì ERD song song có thể lệch schema.
### 4.2. 19 bảng mục tiêu
Branches, Courts, Users, MembershipTiers, Customers, PriceRules, FixedSchedules, Bookings, BookingPriceDetails, Payments, BankTransactions, RefundRequests, PointTransactions, SystemSettings, AuditLogs, DataProtectionKeys, BookingCodeSequences, ExternalLogins, VerificationChallenges.
### 4.3. Điểm thiết kế v2.3
Giá snapshot theo revision; snapshot account/policy trên booking; ledger tiền append-only lưu snapshot BIN/số tài khoản AeroZone cho BankTransfer; BIN inbox nullable và khớp thu tay theo D-17b; refund obligation riêng; award/adjustment điểm; durable bank inbox; idempotency receipt trong audit; lịch sử activation sân; verified contacts trên Customer, Google subject riêng, OTP có HMAC/retention và contact snapshot trên Booking; PK/FK/index/CHECK theo DATABASE_DESIGN. Không có bảng slot riêng. Chưa có migration/seed thực thi.

## 5. MA TRẬN PHÂN QUYỀN VAI TRÒ (RBAC MATRIX)
SRS §10 là ma trận đầy đủ, DECISIONS R3 là rule chi tiết. Admin toàn hệ thống, Manager chi nhánh mình và Staff, Staff vận hành/thu tiền/yêu cầu hoàn theo scope, Customer own profile/bookings tại mọi chi nhánh active. Manager/Admin mới duyệt/xác nhận hoàn, đối soát; Admin mới soft-delete khách/config account. Exact-phone lookup ngoài scope chỉ trả tối thiểu, không lộ lịch sử. BranchId trái quyền 403, Customer IDOR 404. Ba lớp UI, endpoint và service; UI không thay auth.

## 6. HỆ THỐNG QUY TẮC NGHIỆP VỤ CỐT LÕI (BUSINESS RULES)
BR-01…BR-29 giữ tại SRS §6; chi tiết chuẩn tại DECISIONS R1–R7. Giờ 06:00–24:00, 36 slot, min 60, max default 240, Gap Rule khi tạo/đổi, Serializable và lock order. Online deadline/hold cap giờ bắt đầu, partial hết hạn hoàn toàn bộ; Counter/System pending hủy khi đến Start. Price block decimal, round Original/Final, cọc cap, không Payment 0. Refund request trước settlement; điểm target net, khách lẻ 0; PayRef AZ+8, fake trước SePay. Không chép lại công thức/ERD trong Overview.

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

- **Đặt sân nhiều bước**: Lưới mobile branch/ngày và slot liên tục, giá preview; Tiếp theo chỉ giữ draft. Form hiển thị lịch, giá/cọc và chính sách, yêu cầu tên và SĐT liên hệ. Sau khi server kiểm lại và commit, chọn VietQR/quầy theo nghiệp vụ cọc và xem kết quả.
- **Xác thực và đăng ký**: Customer dùng username hiện có hoặc email/SĐT đã xác thực với mật khẩu theo R6, hoặc Google. Đăng ký email, SĐT hoặc Google với họ tên và ít nhất một liên hệ verified; username nội bộ tự sinh. Google-only không cần local password. Nhân sự giữ username/mật khẩu. Email/SMS OTP hỗ trợ xác thực liên hệ, đổi liên hệ và reset; không dùng thay mật khẩu đăng nhập.
- **Liên hệ trên đơn**: Phone tự điền nếu có, chỉnh được. Checkbox cập nhật vào profile mặc định tắt. Khi bật và cần đổi/xác minh, SMS OTP gắn draft; chỉ đổi hồ sơ và SecurityStamp nếu Booking commit. Đơn cũ giữ snapshot khi profile đổi.
- **Quản lý lịch sử đặt sân**: Theo dõi các đơn đã đặt, **chuyển khoản cọc bằng mã VietQR, hệ thống tự xác nhận khi tiền về** (kèm **đồng hồ đếm ngược theo deadline/hold R1**), hỗ trợ tự hủy đơn (hoàn theo snapshot policy R2) hoặc đổi lịch chơi sang ngày khác.
- **Hoàn tiền và phiếu nội bộ**: Hủy đơn có xem trước khoản giữ lại và khoản hoàn theo snapshot. Staff tạo yêu cầu trong chi nhánh cho phần hoàn theo chính sách hoặc thu thừa theo sổ tiền. Manager/Admin tách bước duyệt và ghi nhận khoản đã thực trả. Phiếu A5/80 mm thể hiện riêng khoản chờ hoàn và khoản đã trả.
- **Quản lý điểm thưởng & Hạng thẻ**: Xem huy hiệu hạng thẻ, % chiết khấu đang hưởng, thanh tiến trình thăng hạng (Progress Bar) và bảng chi tiết từng lượt cộng/trừ điểm.

### 7.3. Phân hệ Quản Trị Hệ Thống Toàn Diện (Admin)

- **Quản lý chi nhánh (3 seed)**: Danh sách, thêm mới, sửa địa chỉ, hotline, kích hoạt/tạm dừng.
- **Quản lý sân đấu (18 seed)**: Phân loại sân (Sân Tiêu Chuẩn, Sân VIP / Thi Đấu), cấu hình cơ sở sở hữu.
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
- **Tác vụ nền**: Hủy Online Pending quá H và Counter/System Pending tới Start, NoShow theo R1.
- **Nhật ký hoạt động (Audit)**: Admin xem/lọc mọi hành động tạo/sửa/hủy, thanh toán, đổi quyền, đăng nhập thất bại.
- **Chống ghi trùng**: Nút bị khóa sau khi bấm và request mang `IdempotencyKey` — bấm đúp không sinh hai khoản thu.
- **Đồng bộ nhiều người dùng**: Hai nhân viên cùng thao tác một đơn không ghi đè nhau (`RowVersion`); xung đột được báo bằng thông báo rõ ràng.
- **Kiểm tra sức khỏe & log**: `/health/live`, `/health/ready`, log có `CorrelationId`.

### 7.6. Thanh Toán Chuyển Khoản Tự Động (VietQR + Webhook)

**Luồng của khách**: chọn khung giờ → chọn **"Chuyển khoản ngân hàng"** (hoặc "Thanh toán cọc tại quầy") → trang thanh toán hiển thị **mã VietQR** (đúng số tiền cọc còn thiếu, nội dung = mã `PayRef`), thông tin tài khoản, nút sao chép, đồng hồ đếm ngược → khách quét bằng app ngân hàng → vài giây sau trang tự đổi sang **"Đã nhận cọc – đơn đã xác nhận"** (không cần tải lại trang), lưới lịch của lễ tân đổi màu theo thời gian thực.

**Cách hệ thống biết tiền đã về**: tài khoản ngân hàng của chi nhánh được liên kết với một nhà cung cấp thông báo biến động số dư (SePay, Casso, payOS…). Khi có tiền vào, nhà cung cấp gọi webhook `https://<tên-miền>/webhooks/bank/<nhà-cung-cấp>`; hệ thống xác thực khóa, **lưu giao dịch trước**, chống trùng theo mã giao dịch, khớp `PayRef`, ghi `Payment(Deposit, BankTransfer)` rồi chuyển đơn sang `Confirmed` nếu đủ cọc và đúng hạn (BR-24/R4).

**Màn hình đối soát** `/manage/bank-transactions` (Admin; Manager chỉ chi nhánh mình): xử lý các giao dịch sai nội dung, chuyển thừa, tiền về muộn sau khi đơn đã hủy; mọi thao tác ghi audit.

**Điểm cần lưu ý**

- Tiền đi thẳng vào tài khoản chủ sân; hệ thống **không giữ tiền, không xử lý thẻ**, không tự hoàn tiền.
- Cần chọn nhà cung cấp, liên kết tài khoản ngân hàng và máy chủ phải **truy cập được từ Internet qua HTTPS** để nhận webhook.
- Webhook có thể bị lỡ → có tác vụ đối soát định kỳ 5 phút (nếu nhà cung cấp hỗ trợ) và gán thủ công.
- Chi tiết thiết kế: **SDS mục 18**; yêu cầu: **SRS mục 4.12** (FR-BNK-01…18, UC-32…35, BR-24, UAT-15…21).

---

## 8. TÀI KHOẢN MẪU & DỮ LIỆU KHỞI TẠO (SEED DATA)

Mật khẩu mặc định cho toàn bộ các tài khoản thử nghiệm là: `123456`

> ⚠️ **Chỉ dùng ở Development/Staging cô lập.** Ở Production hệ thống chỉ tạo **một** tài khoản Admin với mật khẩu lấy từ biến môi trường `SEED_ADMIN_PASSWORD` và bắt buộc đổi ở lần đăng nhập đầu; tuyệt đối không dùng mật khẩu mặc định (6 ký tự không đạt chính sách mật khẩu ≥ 8 ký tự).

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

> 📌 Bảng trên gồm **11 tài khoản** (1 Admin + 3 Manager + 4 Staff + 3 Customer); ngoài ra seeder tạo hồ sơ khách **"Khách lẻ"** dùng cho walk-in không nhập tên (bị loại khỏi báo cáo Top khách hàng). Ba Customer mẫu có verified contact giả trong fixture cô lập, seed không có Google identity thật, OTP hoặc bí mật.

---

## 9. HƯỚNG DẪN CÀI ĐẶT, CẤU HÌNH & VẬN HÀNH

### 9.1. Yêu cầu môi trường
Windows/Linux/macOS; SDK 8.0.424 ghim global.json, net8.0 PRN212 demo cô lập; EF/tool patch 8.0.30 nếu tương thích. SQL Server 2022 Docker (host 14330), Docker Compose/Testcontainers. Máy chủ Windows MSSQLSERVER hiện có theo báo cáo Day 01: không dừng/sửa. Giữ 7 project và 7 lock file. AZ-004 tạo database dev/test cô lập sau khi nhận duyệt schema 19 bảng. Trình duyệt Chrome/Edge/Firefox/Safari hiện đại.

### 9.2. Cấu hình chuỗi kết nối
AZ-004 dùng `Server=localhost,14330;Database=AeroZoneDb;...` qua User Secrets/env, không commit credentials. SQL container nội bộ 1433. Encrypt/TLS trusted ở staging; TrustServerCertificate=True chỉ dev. Không kết nối SQL Windows hiện có khi chạy migration/test. Chưa thực hiện ở AZ-003.

### 9.3. Khởi tạo CSDL & dữ liệu mẫu
AZ-004 mới tạo InitialCreate migration, review generated SQL, apply vào dev/test DB xác nhận, seed idempotent theo DATABASE_DESIGN §6. CLI --seed-only/--verify theo SDS §14.4 và R5. Production migration bằng account riêng, không seed demo; .NET 8 không production. Không copy lệnh seed/migration cũ chạy trước AZ-004.

### 9.4. Kiểm thử tự động (Run Automated Tests)

```powershell
dotnet test                                   # toàn bộ (cần Docker cho nhóm IntegrationTests)
dotnet test tests/AeroZone.UnitTests    # test đơn vị thực tế, không cần Docker
```

### 9.5. Khởi chạy ứng dụng

```powershell
dotnet run --project src/AeroZone.Web
```

Mở địa chỉ HTTPS in ra ở console (ví dụ `https://localhost:5001`). Đăng nhập bằng một tài khoản mẫu ở [Mục 8](#8-tài-khoản-mẫu--dữ-liệu-khởi-tạo-seed-data): vai trò Admin/Manager/Staff vào `/ops/schedule`, Customer vào `/portal/search`. Khách mới có thể tự đăng ký tại `/account/register` sau AZ-007. Cấu hình Google, Email/SMS và HMAC qua User Secrets hoặc env, fake chỉ Dev/test; AZ-029 kiểm client ID, redirect URI, credentials, sender, chi phí, quota và điều kiện gửi thật.

### 9.6. Chạy bằng Docker (Staging / demo)

```powershell
docker compose up -d --build     # web + SQL Server; đặt SA_PASSWORD, APP_DB_PASSWORD trong file .env (không commit)
docker compose exec web dotnet AeroZone.Web.dll --seed-only # chi dev/demo da duoc cau hinh; staging migration rieng
```

Phía trước cần reverse proxy (Nginx/IIS) cho TLS, HSTS và `X-Forwarded-*`. Container đặt `TZ=Asia/Ho_Chi_Minh`.

### 9.7. Cấu hình thanh toán chuyển khoản tự động
AZ-023 fake provider trong local/CI/demo, không liên kết tài khoản thật. AZ-024 xác minh provider (SePay ứng viên), ngân hàng/gói phí, auth/response/retry, API đối soát và test mode; sau duyệt mới cấu hình webhook HTTPS, secrets env, tài khoản nhận từng branch. Real gate có kiểm thử QR và giao dịch thật nhỏ được phép, runtime còn hỗ trợ. Hằng ngày đối soát queue/sao kê; không công khai demo .NET 8. Chi tiết SDS §18 và DECISIONS R4.

### 9.8. Vận hành

- **Kiểm tra sức khỏe**: `/health/live`, `/health/ready` (kiểm tra DB).
- **Log**: Serilog (console JSON + file xoay vòng, giữ 30 ngày); mọi lỗi 500 hiển thị `CorrelationId` để tra log.
- **Sao lưu**: full hằng đêm + log giao dịch mỗi 15 phút; kiểm thử khôi phục mỗi quý.
- **Tác vụ nền**: `Workers:Enabled=true` ở đúng một instance.

---

## 10. KIỂM THỬ & NGHIỆM THU CHẤT LƯỢNG (QA & VERIFICATION)

### 10.1. Chiến Lược Kiểm Thử Tự Động

- **Mục tiêu**: bộ **test nghiệp vụ theo RTM** (100% Passed, 0 Failed, 0 Skipped) đặt trong `AeroZone.UnitTests`, **test nghiệp vụ của từng module phải xanh trước khi xây UI module đó**.
- **Phạm vi kiểm thử bao phủ**:
  - `RolePermissionMatrixTests`: 11 bài kiểm thử tích hợp E2E xác thực ma trận phân quyền theo vai trò (mở rộng thành `AuthorizationMatrixTests`: 19 chức năng × 4 vai trò qua `WebApplicationFactory`).
  - `ChecklistAuditTests`: Kiểm toán mã nguồn bằng Reflection, chứng minh **không dùng `alert()`/`Html.Raw` với dữ liệu người dùng** (kiểm bằng `ArchitectureTests`) và **triệt tiêu hoàn toàn lỗi N+1 queries** qua Eager Loading.
  - `BookingServiceTests` & `PricingAndTierServiceTests`: Kiểm chứng toàn bộ các trường hợp nghiệp vụ: trùng giờ (BR-03), khoảng trống 30 phút (BR-04), vắt qua 2 khung giá (BR-07), cuối tuần (BR-08), giảm giá hội viên (BR-09), làm tròn cọc (BR-11), hủy hoàn cọc (BR-14).
  - `CustomerAccessSecurityTests`: Kiểm chứng chặn đứng truy cập chéo dữ liệu của khách hàng khác tại tầng Service.
  - `ReportServiceTests`: Kiểm chứng số liệu thống kê doanh thu, tỷ lệ lấp đầy sân khớp 100% khi đối soát trực tiếp bằng script SQL độc lập.
  - **Kiểm thử tích hợp, bảo mật, đồng thời**: `ConcurrencyTests` (50/1.000 yêu cầu song song trên SQL Server thật qua Testcontainers, kỳ vọng đúng 1 đơn thành công và 0 cặp đơn chồng lấn), `AuthorizationMatrixTests` (mọi endpoint có chính sách tường minh; ma trận 19 chức năng × 4 vai trò qua `WebApplicationFactory`), `IdorTests` (khách A truy cập đơn khách B → 404; Manager đổi `branchId`), `LockoutTests`, `IdempotencyTests`, `WorkerTests` (BR-22/BR-23, chạy hai lần không đổi kết quả), `BankReconciliationTests` (các nhánh BR-24/R4; cùng một giao dịch gửi 20 lần song song → đúng một khoản thu; giao dịch xử lý dở được quét lại), `PayRefTests`, `VietQrTests`, `BankWebhookSecurityTests` (sai khóa → 401, quá 64 KB → 413), `ArchitectureTests`, kiểm thử header bảo mật/CSRF/rate limit và E2E Playwright.

> ⚠️ **Lưu ý**: EF InMemory không hỗ trợ giao dịch/mức cô lập thật nên không chứng minh được BR-06; vì vậy có thêm test đồng thời trên SQL Server thật (Testcontainers).

### 10.2. Lệnh Tự Động Nghiệm Thu 1-Click Trên Máy Mới (DoD Final Verification)

Chỉ cần chạy lệnh sau để ứng dụng tự động kiểm tra tính toàn vẹn của CSDL, cấu hình và in báo cáo kết quả theo checklist thực tế, không thay UAT:

```powershell
dotnet run --project src/AeroZone.Web -- --verify
```

Lệnh kiểm tra thêm: bảng giá phủ kín cả hai loại ngày, không tồn tại hai đơn chồng lấn, `PaidAmount` khớp tổng `Payments`, điểm từng Completed khớp target và ledger; khách lẻ/target 0 không Award, không còn tài khoản mật khẩu mặc định ở Production; trả mã thoát ≠ 0 khi thất bại để CI dừng.

---

## 11. TÀI LIỆU LIÊN QUAN & CÁC ĐIỂM CẦN CHỐT

### 11.1. Tài liệu đi kèm

| Tài liệu                                                        | Nội dung                                                                                                                                                                |
| --------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **SRS** – _Đặc tả yêu cầu hệ thống Quản lý Sân Cầu Lông (Web)_  | Use case, yêu cầu chức năng, quy tắc nghiệp vụ BR-01…BR-29, yêu cầu phi chức năng, RBAC, truy vết, kịch bản UAT, danh mục lỗi                                           |
| **SDS** – _Đặc tả thiết kế hệ thống Quản lý Sân Cầu Lông (Web)_ | Quyết định kiến trúc, lược đồ dữ liệu, thiết kế service, lưới lịch, bảo mật, đồng thời, thanh toán chuyển khoản tự động, báo cáo, triển khai, kiểm thử, kế hoạch sprint |

### 11.2. Quyết định và phê duyệt
D-01…D-19 và D-17a/D-17b đã được duyệt ở AZ-002.5. D-20…D-22 được duyệt ngày 30/11/2026 trong yêu cầu AZ-003.5. Xem DECISIONS.md. Provider thật, chuyển tiền thật và production cần phê duyệt riêng.

## 12. Baseline AeroZone v2.3
- AZ-003 đã push main tại `499a1bc`. AZ-003.5 mở rộng hợp đồng và model trước InitialCreate của AZ-004.
- Đúng 19 bảng, 11 settings và 12 module. Giữ mã UC-01…35, BR-01…24 và UAT-01…30, bổ sung UC-36…40, BR-25…29 và UAT-31…38. Giữ 3×6 sân, 11 tài khoản và khách lẻ; fixture tại DATABASE_DESIGN §6.
- ROADMAP giữ 30 gói chính và thêm AZ-003.5. Phạm vi tăng, thời gian lịch cần đo lại. Commit/push main sau review và phê duyệt. Kiểm SQL Server và provider thật theo milestone tương ứng.
