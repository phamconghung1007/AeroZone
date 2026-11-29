# SDS — Đặc tả thiết kế hệ thống Quản lý Sân Cầu Lông (Web ASP.NET Core 8)

*Software Design Specification · v2.1 · Đi kèm tài liệu SRS · Môn PRN212 · Kế hoạch triển khai hệ thống web*

> Baseline v2.1 đề xuất, 29/11/2026. Dự án greenfield theo giả định; chưa có mã nguồn/test cũ để xác minh. Các quyết định thay đổi nghiệp vụ trong DECISIONS.md cần chủ dự án duyệt trước khi triển khai. .NET 8 giữ vì PRN212, chỉ dùng demo/học tập; đã hết hỗ trợ 10/11/2026, production phải chuyển sang runtime được hỗ trợ.

## 1. Giới thiệu

### 1.1. Mục đích và phạm vi
Tài liệu mô tả **cách** hiện thực các yêu cầu trong SRS: kiến trúc, lược đồ dữ liệu, thiết kế từng tầng, bảo mật, đồng thời, thanh toán chuyển khoản tự động, triển khai, kiểm thử và kế hoạch sprint. Mã yêu cầu (`FR-*`, `NFR-*`, `BR-*`, `UC-*`, `A-*`, `D-*`) tham chiếu trực tiếp SRS.

**Lưu ý về mã mẫu**: các đoạn code là *khung minh họa có thể biên dịch về ý tưởng*, chưa được chạy trên dự án thật; chữ ký phương thức là đề xuất. Khi hiện thực, đối chiếu với mã nguồn nghiệp vụ hiện có của dự án.

### 1.2. Nguyên tắc thiết kế (xếp theo ưu tiên)
1. **Đúng đắn trước tiên** – không đặt trùng sân, không sai tiền, không để dữ liệu nửa vời (NFR-REL-03/04).
2. **Tái sử dụng nghiệp vụ đã kiểm chứng** – tầng Service và bộ test nghiệp vụ (213 test cũ nếu có) được giữ làm lưới an toàn (C-02).
3. **An toàn mặc định** – từ chối theo mặc định; quyền kiểm ở server và ở service (NFR-SEC-01).
4. **Đơn giản đủ dùng** – MVC + JavaScript thuần cho đúng chỗ cần tương tác, không dùng SPA nặng cho nhóm nhỏ.
5. **Kiểm thử được** – mọi phụ thuộc ngoại cảnh (thời gian, người dùng hiện tại, DB, nhà cung cấp thanh toán) đi qua interface.
6. **Vận hành được** – log có cấu trúc, health check, cấu hình theo môi trường, triển khai bằng container.

## 2. Quyết định kiến trúc (ADR)
| ID | Quyết định | Phương án đã cân nhắc | Lý do chọn | Hệ quả/đánh đổi |
|---|---|---|---|---|
| ADR-01 | **ASP.NET Core 8 MVC (Razor Views) + JSON endpoint cho lưới lịch** | Blazor Server; Razor Pages; Web API + React/Vue | Render phía server nhanh, dễ bảo mật, hợp với tầng Service sẵn có; Blazor Server giữ trạng thái theo kết nối (khó scale, mất phiên khi rớt mạng); SPA tăng gấp đôi khối lượng việc | Tự viết JS cho lưới lịch và xem trước giá |
| ADR-02 | **4 project**: Domain, Application, Infrastructure, Web (+ Tests) | 1 project; 3 project | Tách sạch giao diện khỏi nghiệp vụ; kiểm được bằng test kiến trúc | Thêm thời gian dựng nền ở Sprint 0 |
| ADR-03 | **Cookie authentication trên bảng `Users` + BCrypt** | ASP.NET Core Identity; JWT | Giữ lược đồ người dùng riêng; vô hiệu phiên ngay khi khóa tài khoản; JWT không cần cho ứng dụng render phía server | Tự chịu trách nhiệm khóa tạm, đặt lại mật khẩu (đã thiết kế ở mục 8) |
| ADR-04 | **`AddDbContextFactory` + `AppDbContext` phạm vi request** | Chỉ `AddDbContext` | Service tạo context ngắn hạn cho từng thao tác; worker nền dùng được factory | Mỗi phương thức service là một đơn vị công việc |
| ADR-05 | **SignalR** đồng bộ lịch realtime | Polling; Server-Sent Events | Tích hợp sẵn, tự dự phòng long polling, có nhóm kết nối | Scale-out cần Redis backplane (A-13) |
| ADR-06 | **Bootstrap 5.3 + Bootstrap Icons + Chart.js 4 + ES modules thuần, tự host** | Tailwind; MudBlazor; React | Nhẹ, học nhanh, không cần bundler, CSP chặt | Giao diện tối giản |
| ADR-07 | **Hóa đơn = trang HTML + CSS `@media print`** (PDF tùy chọn qua QuestPDF) | PDF bắt buộc | In trực tiếp từ trình duyệt, không cần driver | Khung in phụ thuộc trình duyệt → cần hướng dẫn cấu hình máy in |
| ADR-08 | **`BackgroundService`** cho tác vụ nền | Hangfire; Quartz | Ít phụ thuộc, nghiệp vụ đơn giản (quét mỗi phút) | Không có dashboard; phải tự đảm bảo idempotent |
| ADR-09 | **Serializable + chỉ mục khóa phạm vi + retry** cho đặt sân | `sp_getapplock` theo (sân, ngày); ràng buộc EXCLUDE (SQL Server không có) | Đúng BR-06; ràng buộc chống chồng lấn không biểu diễn được bằng `UNIQUE` | Cần index đúng và xử lý deadlock (mục 9); `sp_getapplock` là phương án dự phòng nếu đo tải thấy nhiều deadlock |
| ADR-10 | **`TimeProvider` (.NET 8) qua `IClock`** | `DateTime.Now` | Kiểm thử được, một múi giờ duy nhất (A-01) | Cấm `DateTime.Now/UtcNow` bằng analyzer |
| ADR-11 | **`Result<T>`** cho lỗi nghiệp vụ; ngoại lệ chỉ cho lỗi bất thường và vi phạm quyền | Ngoại lệ mọi nơi | Thống nhất, dễ ánh xạ sang `ModelState`/`ProblemDetails` | Cần quy ước mã lỗi (Phụ lục A SRS) |
| ADR-12 | **FluentValidation** cho DTO vào | DataAnnotations | Quy tắc phức tạp, dùng chung cho form và API | Thêm 1 gói NuGet |
| ADR-13 | **Enum lưu dạng chuỗi** (`HasConversion<string>`) kèm CHECK | Lưu số | Dễ đọc trong DB, an toàn khi thêm giá trị | Đổi tên enum phải có migration dữ liệu |
| ADR-14 | **Test tích hợp trên SQL Server thật (Testcontainers)** bên cạnh InMemory | Chỉ InMemory | InMemory không kiểm được giao dịch/cô lập | CI chậm hơn vài phút, cần Docker |
| ADR-15 | **Post-Redirect-Get cho form + AJAX cho màn hình tương tác cao** | Toàn AJAX | CRUD danh mục dùng form (ít lỗi, dễ test); lưới lịch/xem trước giá dùng AJAX | Hai kiểu xử lý lỗi cần thống nhất (mục 7.8) |
| ADR-16 | **Chuyển khoản tự động bằng mã VietQR theo đơn (PayRef) + webhook biến động số dư**, qua `IBankTransferProvider` (mục 18) | Cổng link thanh toán có ký (payOS); cổng thẻ/ví (VNPay, MoMo); chỉ đối soát thủ công | Tiền vào thẳng tài khoản chủ sân, tích hợp gọn, đổi nhà cung cấp không ảnh hưởng nghiệp vụ | Phụ thuộc nhà cung cấp thông báo; cần hàng đợi đối soát; webhook phải công khai trên HTTPS |

## 3. Kiến trúc tổng thể

### 3.1. Góc nhìn logic (các tầng)
```
┌────────────────────────────────────────────────────────────┐
│ AeroZone.Web   (ASP.NET Core MVC)                     │
│  Controllers · ViewModels · Views (Razor) · wwwroot (JS/CSS)│
│  Hubs (SignalR) · Workers · Authorization · Middleware      │
└──────────────────────────────▲─────────────────────────────┘
                               │ gọi interface
┌──────────────────────────────┴─────────────────────────────┐
│ AeroZone.Application                                  │
│  Interfaces (IBookingService…) · DTOs · Result<T> · Validators│
│  Bộ luật thuần: PricingCalculator · GapRule · ScheduleMatrix │
│  ICurrentUser · IClock · IAuditWriter · IBookingNotifier     │
│  IBankTransferProvider                                       │
└──────────────────────────────▲─────────────────────────────┘
                               │ implements
┌──────────────────────────────┴─────────────────────────────┐
│ AeroZone.Infrastructure                               │
│  AppDbContext · Fluent configs · Migrations · Seeder        │
│  Triển khai Service (EF Core) · BCrypt · Provider thanh toán│
│  SMTP · Audit                                               │
└──────────────────────────────▲─────────────────────────────┘
                               │ SQL (Serializable, chỉ mục phạm vi)
                       Microsoft SQL Server

 AeroZone.Domain: Entities · Enums · Constants · Exceptions (không phụ thuộc gì)
```
Ghi chú thực dụng: các service truy vấn EF Core trực tiếp (`Include`, LINQ) nên **triển khai service đặt ở Infrastructure**; Application chỉ giữ hợp đồng (interface), DTO và các bộ luật thuần không dính EF (tính giá, Gap Rule, sinh ma trận).

### 3.2. Cấu trúc solution
```
AeroZone.sln
├─ src/
│  ├─ AeroZone.Domain/        Entities, Enums, Exceptions
│  ├─ AeroZone.Application/   Abstractions, Common (Result<T>…), Rules, Services (interface), Dtos, Validators
│  ├─ AeroZone.Infrastructure/ Persistence (DbContext, Configurations, Migrations, Seeding), Services, Security, Payments, Messaging
│  └─ AeroZone.Web/
│      ├─ Program.cs, appsettings*.json
│      ├─ Controllers/ (Account, Ops, Manage, Reports, Portal, Api, BankWebhook, Error)
│      ├─ ViewModels/  Views/ (Shared/_Layout, _Sidebar, _Toast, _ConfirmModal)
│      ├─ Authorization/  Hubs/ScheduleHub.cs  Workers/BookingMaintenanceWorker.cs
│      ├─ Infrastructure/ (HttpContextCurrentUser, SecurityHeadersMiddleware, CliRunner)
│      └─ wwwroot/ (css, js/schedule-grid.js, price-editor.js, booking-form.js, payment-poll.js, lib/)
└─ tests/
   ├─ AeroZone.UnitTests/         (test nghiệp vụ (213 test cũ nếu có) + test mới)
   ├─ AeroZone.IntegrationTests/  (WebApplicationFactory + Testcontainers SQL Server)
   └─ AeroZone.E2E/               (Playwright)
```

### 3.3. Quy tắc phụ thuộc (kiểm bằng test kiến trúc)
| Từ \ Đến | Domain | Application | Infrastructure | Web | EF Core / ASP.NET |
|---|:-:|:-:|:-:|:-:|:-:|
| **Domain** | – | ✖ | ✖ | ✖ | ✖ |
| **Application** | ✔ | – | ✖ | ✖ | ✖ |
| **Infrastructure** | ✔ | ✔ | – | ✖ | EF Core ✔, ASP.NET ✖ |
| **Web** | ✔ | ✔ | ✔ (chỉ để đăng ký DI) | – | ✔ |

`ArchitectureTests` (NetArchTest) bắt buộc: Domain/Application không tham chiếu `Microsoft.EntityFrameworkCore`, `Microsoft.AspNetCore.*`; controller không dùng `AppDbContext` trực tiếp; không đâu gọi `DateTime.Now/UtcNow`; không `Html.Raw` với dữ liệu người dùng (quét mã).

### 3.4. Thứ tự middleware
1. `UseForwardedHeaders` (khai báo `KnownProxies`) · 2. `UseExceptionHandler("/error/500")` (Production) · 3. `UseHsts` · 4. `UseHttpsRedirection` · 5. Tiêu đề bảo mật (CSP…) · 6. `UseStaticFiles` · 7. `UseSerilogRequestLogging` + `CorrelationId` · 8. `UseRouting` · 9. `UseAuthentication` · 10. `UseRateLimiter` · 11. `UseAuthorization` · 12. `MapControllerRoute`, `MapHub`, `MapHealthChecks`.

### 3.5. Góc nhìn triển khai
```
 Internet ─▶ Nginx / IIS (TLS, HSTS, gzip, cache tĩnh) ─▶ Kestrel: AeroZone.Web (1 instance, A-13)
 Nhà cung cấp thông báo CK ─▶ HTTPS /webhooks/bank/*  ─────┤  ├─▶ SQL Server (mạng nội bộ, cổng 1433 không mở ra Internet)
                                                            │  ├─▶ Volume: file log
                                                            │  └─▶ SMTP (tùy chọn)
 Môi trường: Development (máy dựng) · Staging (dữ liệu mẫu, tên miền thật) · Production
```
Khi scale-out: thêm Redis làm backplane SignalR; khóa mã hóa cookie đã nằm trong DB nên các instance dùng chung; worker nền chỉ bật ở một instance (`Workers:Enabled`).

### 3.6. Khung `Program.cs`
```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog((ctx, lc) => lc.ReadFrom.Configuration(ctx.Configuration).Enrich.FromLogContext());

builder.Services
    .AddApplication()                               // validators, rule engines
    .AddInfrastructure(builder.Configuration);      // DbContext, services, hasher, clock, providers

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();   // KHÔNG singleton
builder.Services.AddSingleton<IBookingNotifier, SignalRBookingNotifier>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(CookieSetup.Configure);
builder.Services.AddAuthorization(AuthorizationSetup.Configure);
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddSignalR();
builder.Services.AddRateLimiter(RateLimitSetup.Configure);
builder.Services.AddDataProtection().PersistKeysToDbContext<AppDbContext>();
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("db", tags: new[] { "ready" });
builder.Services.AddHostedService<BookingMaintenanceWorker>();

var app = builder.Build();
if (await CliRunner.TryRunAsync(args, app.Services)) return;          // --seed-only, --verify

app.UseForwardedHeaders();
app.UseExceptionHandler("/error/500");
app.UseHsts();
app.UseHttpsRedirection();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStaticFiles();
app.UseSerilogRequestLogging();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.MapHub<ScheduleHub>("/hubs/schedule");
app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new() { Predicate = r => r.Tags.Contains("ready") });
app.Run();
```

## 4. Nền tảng và quy ước chung

### 4.1. Quy ước bắt buộc
| Quy ước | Nội dung |
|---|---|
| Người dùng hiện tại | `ICurrentUser` **phạm vi request**, đọc từ claim của cookie. **Cấm** dùng Singleton giữ "người dùng hiện tại" (lộ phiên giữa người dùng). Worker nền dùng `SystemUser`. |
| Thời gian | Mọi nơi dùng `IClock`; cấm `DateTime.Now/UtcNow`. |
| Truy cập DB | Service dùng `IDbContextFactory<AppDbContext>`; mỗi phương thức public là một đơn vị công việc. |
| Thông báo cho người dùng | Không `alert()`/`confirm()` gốc: xác nhận bằng modal, thông báo bằng toast. |
| Lỗi nghiệp vụ | Trả `Result<T>` có mã lỗi chuẩn; vi phạm quyền ném `ForbiddenException`. |
| Bí mật | Không commit; dùng biến môi trường/User Secrets. |

### 4.2. Sprint 0 – greenfield foundation
Tạo solution, DI, IClock, ICurrentUser, Result, schema Code First, migrations, seed, CI và architecture tests. Nếu phát hiện code/test cũ, kiểm kê và chuyển từng phần; không giả định có 213 test. Test nghiệp vụ của từng module phải xanh trước UI module đó. Xem ROADMAP.md.

## 5. Thiết kế dữ liệu

### 5.1. Danh mục bảng
| Bảng | Cột chính | Ràng buộc / chỉ mục |
|---|---|---|
| `Branches` | Id, Name, Address, Phone, IsActive, CreatedAt, `BankName`, `BankBin`, `BankAccountNumber`, `BankAccountName` | `UQ(Name)`; 4 cột `Bank*` đều NULL = chưa bật chuyển khoản tự động |
| `Courts` | Id, BranchId, Name, CourtType, IsActive | `UQ(BranchId, Name)` |
| `Users` | Id, BranchId?, Username, PasswordHash, FullName, Role, IsActive, FailedLoginCount, LockoutEnd?, LastLoginAt?, MustChangePassword, SecurityStamp, CreatedAt | `UQ(Username)` (không phân biệt hoa thường); CHECK vai trò–chi nhánh |
| `Customers` | Id, UserId?, MembershipTierId, FullName, PhoneNumber, Email, TotalPoints, IsActive | `UQ(PhoneNumber)`; `UQ(UserId) WHERE UserId IS NOT NULL` |
| `MembershipTiers` | Id, Name, MinPoints, DiscountPercent, Description | `UQ(Name)`, `UQ(MinPoints)`; CHECK 0–100 |
| `PriceRules` | Id, DayType, StartMinute, EndMinute, PricePerHour, IsActive | CHECK (DC-04); `IX(DayType, StartMinute)` |
| `Bookings` | Id, BookingCode, CourtId, CustomerId, FixedScheduleId?, StartTime, EndTime, OriginalAmount, DiscountPercent, FinalAmount, DepositAmount, PaidAmount, Status, BookingType, Channel, `PayRef?`, CreatedAt, CreatedByUserId?, UpdatedAt?, CancelledAt?, CancelReason?, RowVersion | `UQ(BookingCode)`; **`IX_Bookings_Court_Start (CourtId, StartTime) INCLUDE (EndTime, Status)`**; `IX(CustomerId, StartTime DESC)`; `IX(Status, CreatedAt) WHERE Status='Pending'`; `UQ(FixedScheduleId, StartTime) WHERE FixedScheduleId IS NOT NULL`; `UQ(PayRef) WHERE PayRef IS NOT NULL` |
| `FixedSchedules` | Id, CourtId, CustomerId, DayOfWeek, StartTime, EndTime, StartDate, EndDate, IsActive | `IX(CourtId, DayOfWeek) WHERE IsActive = 1` |
| `Payments` | Id, BookingId, Amount, PaymentMethod, PaymentType, PaymentTime, Notes, CreatedByUserId, IdempotencyKey?, ReferenceCode?, BankTransactionId? | `IX(BookingId)`; `UQ(IdempotencyKey) WHERE IdempotencyKey IS NOT NULL` |
| `BankTransactions` | Id (bigint), Provider, ProviderTxnId, ReferenceCode, AccountNumber, Amount, Content, TransactionTime, ReceivedAt, ProcessedAt, Status, BranchId?, BookingId?, PaymentId?, ResolvedByUserId?, ResolutionNote, RawJson | `UQ(Provider, ProviderTxnId)`; `IX(Status, ReceivedAt)`; `IX(BookingId)` |
| `PointTransactions` | Id, CustomerId, BookingId?, Points, Reason, CreatedAt | `IX(CustomerId, CreatedAt DESC)`; `UQ(BookingId) WHERE BookingId IS NOT NULL AND Points > 0` |
| `SystemSettings` | Key, Value, Description | PK(Key) |
| `AuditLogs` | Id (bigint), UserId?, Username, Action, EntityType, EntityId, OldValues?, NewValues?, IpAddress, CorrelationId, CreatedAt | `IX(CreatedAt DESC)`, `IX(EntityType, EntityId)`, `IX(UserId, CreatedAt)` |
| `DataProtectionKeys` | Id, FriendlyName, Xml | Do EF Core DataProtection tạo |

### 5.2. Giá trị liệt kê (lưu chuỗi – ADR-13)
| Enum | Giá trị |
|---|---|
| `Role` | Admin, Manager, Staff, Customer |
| `BookingStatus` | Pending, Confirmed, CheckedIn, Completed, Cancelled, NoShow |
| `BookingType` | Single, Fixed, WalkIn |
| `BookingChannel` | Counter, Online, System |
| `DayType` | Weekday, Weekend |
| `PaymentMethod` | Cash, BankTransfer |
| `PaymentType` | Deposit, Final, Refund |
| `BankTxnStatus` | Received, Matched, Partial, Excess, NeedsReview, LateOrInvalid, Unmatched, Ignored, Resolved |

### 5.3. Cấu hình Fluent API tiêu biểu
```csharp
public sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> b)
    {
        b.ToTable("Bookings", t =>
        {
            t.HasCheckConstraint("CK_Bookings_Time", "[EndTime] > [StartTime]");
            t.HasCheckConstraint("CK_Bookings_Amounts",
                "[FinalAmount] >= 0 AND [DepositAmount] >= 0 AND [DepositAmount] <= [FinalAmount] AND [PaidAmount] >= 0");
        });

        b.Property(x => x.BookingCode).HasMaxLength(20).IsRequired();
        b.HasIndex(x => x.BookingCode).IsUnique();
        b.Property(x => x.PayRef).HasMaxLength(10);
        b.HasIndex(x => x.PayRef).IsUnique().HasFilter("[PayRef] IS NOT NULL");

        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.BookingType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Channel).HasConversion<string>().HasMaxLength(20);

        foreach (var p in new[] { nameof(Booking.OriginalAmount), nameof(Booking.FinalAmount),
                                  nameof(Booking.DepositAmount), nameof(Booking.PaidAmount) })
            b.Property(p).HasColumnType("decimal(18,0)");        // VND không có phần lẻ (A-12)

        b.Property(x => x.RowVersion).IsRowVersion();

        // Chỉ mục phục vụ khóa phạm vi khi kiểm tra trùng lịch (mục 9.2)
        b.HasIndex(x => new { x.CourtId, x.StartTime })
         .HasDatabaseName("IX_Bookings_Court_Start")
         .IncludeProperties(x => new { x.EndTime, x.Status });

        b.HasOne(x => x.Court).WithMany().HasForeignKey(x => x.CourtId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.Customer).WithMany(c => c.Bookings).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.NoAction);
    }
}
```

### 5.4. Migration cho các cột/bảng vận hành web (T-SQL minh họa)
```sql
ALTER TABLE dbo.Bookings ADD
    CreatedAt        datetime2(0)  NOT NULL CONSTRAINT DF_Bookings_CreatedAt DEFAULT (SYSDATETIME()),
    CreatedByUserId  int           NULL,
    UpdatedAt        datetime2(0)  NULL,
    CancelledAt      datetime2(0)  NULL,
    CancelReason     nvarchar(200) NULL,
    Channel          nvarchar(20)  NOT NULL CONSTRAINT DF_Bookings_Channel DEFAULT ('Counter'),
    PayRef           varchar(10)   NULL,
    RowVersion       rowversion    NOT NULL;

ALTER TABLE dbo.Users ADD
    FailedLoginCount   int          NOT NULL CONSTRAINT DF_Users_Failed DEFAULT (0),
    LockoutEnd         datetime2(0) NULL,
    LastLoginAt        datetime2(0) NULL,
    MustChangePassword bit          NOT NULL CONSTRAINT DF_Users_MustChange DEFAULT (0),
    SecurityStamp      nvarchar(64) NOT NULL CONSTRAINT DF_Users_Stamp DEFAULT (CONVERT(nvarchar(64), NEWID())),
    CreatedAt          datetime2(0) NOT NULL CONSTRAINT DF_Users_Created DEFAULT (SYSDATETIME());

ALTER TABLE dbo.Payments ADD CreatedByUserId int NULL, IdempotencyKey nvarchar(64) NULL,
                             ReferenceCode nvarchar(100) NULL, BankTransactionId bigint NULL;

ALTER TABLE dbo.Branches ADD BankName nvarchar(50) NULL, BankBin varchar(6) NULL,
                             BankAccountNumber varchar(30) NULL, BankAccountName nvarchar(100) NULL;

CREATE UNIQUE INDEX UQ_Payments_Idem   ON dbo.Payments(IdempotencyKey) WHERE IdempotencyKey IS NOT NULL;
CREATE UNIQUE INDEX UQ_Points_Booking  ON dbo.PointTransactions(BookingId) WHERE BookingId IS NOT NULL AND Points > 0;
CREATE UNIQUE INDEX UQ_Bookings_PayRef ON dbo.Bookings(PayRef) WHERE PayRef IS NOT NULL;
CREATE INDEX IX_Bookings_Pending       ON dbo.Bookings(CreatedAt) WHERE Status = 'Pending';
```
Mọi cột mới đều có mặc định hoặc cho phép NULL nên áp dụng được lên DB đang có dữ liệu. Bảng `BankTransactions`, `AuditLogs` xem mục 18.3 và 8.8.

### 5.5. Tham số hệ thống (`SystemSettings`)
| Khóa | Mặc định | Dùng cho |
|---|---|---|
| `DepositPercent` | 30 | BR-11 |
| `MinDurationMinutes` / `MaxDurationMinutes` | 60 / 240 | BR-02 |
| `DepositDeadlineHours` | 2 | BR-22, FR-POR-03 |
| `FreeCancelHours` | 24 | BR-14 |
| `NoShowGraceMinutes` | 30 | BR-23 |
| `MaxPendingPerCustomer` | 3 | FR-POR-10 |
| `LoginMaxAttempts` / `LoginLockoutMinutes` | 5 / 15 | FR-AUTH-03 |
| `BankTransferGraceMinutes` | 10 | BR-22 (đơn có PayRef) |
| `MinOnlineLeadMinutes` | 30 | AZ-R03 |

Danh sách đủ 11 tham số của hệ thống do seeder quyết định (D-08). Truy cập qua `ISettingsProvider` (cache `IMemoryCache` 60 giây, xóa khi Admin lưu – FR-SET-02), trả về record `BookingSettings` bất biến để các bộ luật thuần không phụ thuộc DB.

### 5.6. Chiến lược dữ liệu mẫu
| Môi trường | Nạp gì | Mật khẩu |
|---|---|---|
| Development / Staging | Toàn bộ dữ liệu mẫu (3 chi nhánh, 18 sân, tài khoản mẫu, bảng giá, hạng thẻ, giao dịch mẫu) | `123456` (chỉ để thử nghiệm) |
| Production | **Chỉ** hạng thẻ, bảng giá khởi tạo, tham số hệ thống và **một** tài khoản Admin; mật khẩu lấy từ biến môi trường `SEED_ADMIN_PASSWORD`, bật bắt buộc đổi | Không bao giờ dùng mật khẩu mặc định (NFR-SEC-10) |

Seeder kiểm tra `IHostEnvironment`; chạy `--seed-only` ở Production mà thiếu `SEED_ADMIN_PASSWORD` thì **dừng và báo lỗi**. Có hồ sơ "Khách lẻ" (SĐT quy ước nội bộ, ví dụ `0000000000`) cho walk-in không nhập tên (A-06); hồ sơ này bị loại khỏi báo cáo "Top khách hàng".

## 6. Thiết kế tầng Application và dịch vụ nghiệp vụ

### 6.1. Thành phần dùng chung
**Quy ước cho mọi service**: (1) tham số cuối là `CancellationToken`; (2) bước đầu luôn kiểm quyền qua `ICurrentUser`; (3) mỗi phương thức public là **một đơn vị công việc**; (4) trả `Result<T>` cho lỗi nghiệp vụ, ném `ForbiddenException` khi vi phạm quyền; (5) không dùng `DateTime.Now`, luôn gọi `IClock`.

```csharp
public sealed record Error(string Code, string Message, string? Field = null);

public sealed class Result<T>
{
    public bool IsSuccess { get; }
    public T? Data { get; }
    public Error? Error { get; }
    private Result(bool ok, T? data, Error? error) { IsSuccess = ok; Data = data; Error = error; }
    public static Result<T> Ok(T data) => new(true, data, null);
    public static Result<T> Fail(Error error) => new(false, default, error);
}

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    int Id { get; }
    string Username { get; }
    Role Role { get; }
    int? BranchId { get; }       // null với Admin/Customer
    int? CustomerId { get; }     // chỉ Customer
}

public interface IClock { DateTime Now { get; } }       // giờ Việt Nam (A-01); bọc TimeProvider
```

**Hợp đồng service (đề xuất)**
```csharp
public interface IBookingService
{
    Task<Result<BookingDto>> CreateAsync(CreateBookingRequest r, CancellationToken ct);
    Task<Result<BookingDto>> CreateWalkInAsync(WalkInRequest r, CancellationToken ct);
    Task<Result<IReadOnlyList<AvailableCourtDto>>> FindAvailableAsync(AvailabilityQuery q, CancellationToken ct);
    Task<Result<BookingDto>> RescheduleAsync(int id, RescheduleRequest r, CancellationToken ct);
    Task<Result<BookingDto>> CancelAsync(int id, CancelRequest r, CancellationToken ct);
    Task<Result<BookingDto>> CheckInAsync(int id, CancellationToken ct);
    Task<Result<BookingDto>> GetAsync(int id, CancellationToken ct);
    Task<PagedResult<BookingRow>> SearchAsync(BookingSearch q, CancellationToken ct);
    Task<Result<PaymentStatusDto>> GetPaymentStatusAsync(int id, CancellationToken ct);       // cho trang thanh toán của khách
}
public interface IPricingService { Task<Result<PriceQuote>> PreviewAsync(PricePreviewRequest r, CancellationToken ct); }
public interface IPaymentService
{
    Task<Result<PaymentDto>> RecordAsync(RecordPaymentRequest r, CancellationToken ct);       // có IdempotencyKey
    Task<Result<PaymentDto>> AdjustAsync(AdjustPaymentRequest r, CancellationToken ct);       // Manager trở lên
}
public interface IScheduleService { Task<Result<ScheduleDayDto>> GetDayAsync(int branchId, DateOnly day, CancellationToken ct); }
public interface IFixedScheduleService
{
    Task<Result<FixedScheduleResultDto>> CreateAsync(CreateFixedRequest r, CancellationToken ct);
    Task<Result<int>> CancelAsync(int fixedScheduleId, CancellationToken ct);
}
```
Các service còn lại: `IBranchCourtService`, `IUserService`, `ICustomerService`, `IReportService`, `IInvoiceService`, `IAuthService`, `IBankReconciliationService` (mục 18).

### 6.2. `BookingService` – đặt sân
**Bộ luật thuần** (không phụ thuộc DB):
```csharp
public static class BookingRules
{
    public const int OpenMinute = 360, CloseMinute = 1440, SlotMinutes = 30;

    public static Error? ValidateTime(DateTime start, DateTime end, BookingSettings s, DateTime now, bool walkIn)
    {
        if (start.Second != 0 || end.Second != 0 || start.Millisecond != 0 || end.Millisecond != 0
            || start.Minute % SlotMinutes != 0 || end.Minute % SlotMinutes != 0)
            return new(ErrorCodes.InvalidMinute, "Giờ bắt đầu và kết thúc phải ở phút :00 hoặc :30.");

        var startMin = (int)start.TimeOfDay.TotalMinutes;
        var endMin = (int)(end - start.Date).TotalMinutes;      // 24:00 = 1440
        if (end <= start || startMin < OpenMinute || endMin > CloseMinute)
            return new(ErrorCodes.OutsideHours, "Chỉ nhận đặt sân trong khung 06:00 – 24:00.");

        var duration = endMin - startMin;
        if (duration < s.MinDurationMinutes) return new(ErrorCodes.DurationMin, $"Thời lượng tối thiểu là {s.MinDurationMinutes} phút.");
        if (duration > s.MaxDurationMinutes) return new(ErrorCodes.DurationMax, $"Thời lượng tối đa là {s.MaxDurationMinutes} phút.");
        if (!walkIn && start < now) return new(ErrorCodes.Past, "Không thể đặt sân vào thời điểm đã qua.");
        return null;
    }
}

public static class GapRule
{
    // active: các đơn KHÔNG bị hủy của cùng sân, cùng ngày
    public static bool Violates(DateTime start, DateTime end, IReadOnlyCollection<(DateTime Start, DateTime End)> active)
    {
        var open  = start.Date.AddMinutes(BookingRules.OpenMinute);
        var close = start.Date.AddMinutes(BookingRules.CloseMinute);
        var prevEnd   = active.Where(b => b.End <= start).Select(b => b.End).DefaultIfEmpty(open).Max();
        var nextStart = active.Where(b => b.Start >= end).Select(b => b.Start).DefaultIfEmpty(close).Min();
        var thirty = TimeSpan.FromMinutes(30);
        return (start - prevEnd) == thirty || (nextStart - end) == thirty;
    }
}
```

**Thuật toán `CreateAsync`**
1. **Kiểm quyền**: Customer → `customerId = ICurrentUser.CustomerId` (bỏ qua giá trị client gửi). Staff/Manager → chi nhánh của sân phải trùng `BranchId` của người dùng. Admin → tùy ý. Sân/chi nhánh không hoạt động → từ chối.
2. **Kiểm tra thuần** `BookingRules.ValidateTime` (BR-01, 02, 05).
3. **Đọc ngoài giao dịch** (nhanh, không khóa): cài đặt (cache), bảng giá (cache), khách và hạng thẻ → `PricingCalculator.Quote` (BR-07/08/09/11).
4. **Mở giao dịch Serializable** trong `ExecutionStrategy` (mục 9.3): đọc các đơn đang hoạt động của sân **trong đúng ngày đó** theo khóa chỉ mục `(CourtId, StartTime)` → BR-03, BR-04. Kiểm giới hạn đơn `Pending` của khách (FR-POR-10).
5. Sinh `BookingCode` (mục 9.5); nếu chọn chuyển khoản, sinh `PayRef` (mục 18.4); gán `Status = Pending`, `Channel`, `CreatedAt`, `CreatedByUserId`; `SaveChanges`; ghi audit **trong cùng giao dịch**; commit.
6. **Sau commit**: `IBookingNotifier.ChangedAsync` (SignalR – mục 10.2). Lỗi gửi thông báo không làm hỏng đơn (chỉ log).

```csharp
public async Task<Result<BookingDto>> CreateAsync(CreateBookingRequest r, CancellationToken ct)
{
    await using var db = await _factory.CreateDbContextAsync(ct);
    var court = await db.Courts.Include(c => c.Branch).FirstOrDefaultAsync(c => c.Id == r.CourtId, ct);
    if (court is null || !court.IsActive || !court.Branch.IsActive) return Fail(ErrorCodes.NotFound, "Sân không khả dụng.");
    if (_user.Role != Role.Customer) _user.EnsureBranchAccess(court.BranchId);

    var customerId = _user.Role == Role.Customer ? _user.CustomerId!.Value : r.CustomerId;
    var s = await _settings.GetAsync(ct);
    var now = _clock.Now;
    if (BookingRules.ValidateTime(r.Start, r.End, s, now, walkIn: false) is { } timeError) return Result<BookingDto>.Fail(timeError);

    var customer = await db.Customers.Include(c => c.MembershipTier).FirstOrDefaultAsync(c => c.Id == customerId && c.IsActive, ct);
    if (customer is null) return Fail(ErrorCodes.NotFound, "Không tìm thấy khách hàng.");

    var quote = PricingCalculator.Quote(r.Start, r.End, await _pricing.GetActiveRulesAsync(ct),
                                        customer.MembershipTier.DiscountPercent, s.DepositPercent);
    if (!quote.IsSuccess) return Result<BookingDto>.Fail(quote.Error!);

    return await _tx.RunSerializableAsync(db, async () =>             // mục 9.3: retry khi deadlock
    {
        var day = r.Start.Date;
        var active = await db.Bookings
            .Where(b => b.CourtId == r.CourtId && b.StartTime >= day && b.StartTime < day.AddDays(1)
                        && b.Status != BookingStatus.Cancelled)
            .Select(b => new { b.StartTime, b.EndTime }).ToListAsync(ct);
        var slots = active.Select(b => (b.StartTime, b.EndTime)).ToList();

        if (slots.Any(b => r.Start < b.EndTime && b.StartTime < r.End)) return Fail(ErrorCodes.Overlap, "Sân đã có người đặt trong khung giờ này.");
        if (GapRule.Violates(r.Start, r.End, slots)) return Fail(ErrorCodes.Gap30, "Lịch đặt này để lại khoảng trống 30 phút không thể sử dụng.");

        var booking = Booking.CreatePending(court, customer, r, quote.Data!, now, _user, ChannelFor(_user.Role));
        booking.BookingCode = await _codes.NextAsync(db, r.Start.Date, ct);
        if (r.PayByBankTransfer && court.Branch.HasBankAccount) booking.PayRef = PayRef.Generate();
        db.Bookings.Add(booking);
        await _audit.WriteAsync(db, "Booking.Create", booking, ct);
        await db.SaveChangesAsync(ct);
        return Result<BookingDto>.Ok(booking.ToDto());
    }, ct);
}
```
*Điểm bắt buộc*: truy vấn `active` phải lọc theo `CourtId` **và** khoảng `StartTime` để SQL Server khóa đúng phạm vi chỉ mục (mục 9.2); không được `ToList()` cả bảng rồi lọc trong bộ nhớ.

**Nhận sân nhanh** (`CreateWalkInAsync`): `start = ⌊now / 30′⌋ × 30′`, `end = start + thời lượng`, `walkIn = true` (bỏ kiểm quá khứ nhưng vẫn kiểm giờ mở cửa, thời lượng), cùng bước 4–6; tạo thẳng `CheckedIn`, `BookingType = WalkIn`, `DepositAmount = 0` (A-06). Nếu vi phạm Gap Rule, trả thêm gợi ý `suggestedEnd` (±30 phút).

**Tìm sân trống** (`FindAvailableAsync`, dùng cho cổng khách và walk-in): với từng sân hoạt động của chi nhánh, tải đơn trong ngày bằng **một** truy vấn gộp `CourtId IN (...)`, rồi áp `ValidateTime` + kiểm trùng + `GapRule` trong bộ nhớ cho khung được hỏi. Không khóa Serializable (chỉ đọc); bước đặt luôn kiểm lại (FR-BKG-04).

### 6.3. `PricingService` và `PricingCalculator`
```csharp
public static class PricingCalculator
{
    public static Result<PriceQuote> Quote(DateTime start, DateTime end, IReadOnlyList<PriceRule> rules,
                                           decimal discountPercent, decimal depositPercent)
    {
        var dayType = start.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? DayType.Weekend : DayType.Weekday;   // BR-08
        var set = rules.Where(r => r.IsActive && r.DayType == dayType).ToList();

        var blocks = new List<PriceBlock>();
        for (var t = start; t < end; t = t.AddMinutes(30))                                                             // BR-07
        {
            var minute = (int)t.TimeOfDay.TotalMinutes;
            var rule = set.FirstOrDefault(r => r.StartMinute <= minute && minute < r.EndMinute);
            if (rule is null) return Result<PriceQuote>.Fail(new(ErrorCodes.PriceNotCovered, "Bảng giá chưa phủ kín khung giờ này."));
            blocks.Add(new PriceBlock(t, t.AddMinutes(30), rule.PricePerHour, rule.PricePerHour / 2m));
        }

        var original = blocks.Sum(b => b.Amount);
        var final    = ApplyDiscount(original, discountPercent);                       // BR-09, làm tròn theo A-12
        var deposit  = Math.Min(final, Math.Ceiling(final * depositPercent / 100m / 1000m) * 1000m);   // BR-11
        return Result<PriceQuote>.Ok(new PriceQuote(blocks, original, discountPercent, original - final, final, deposit));
    }
}
```
**Kiểm tra bảng giá (BR-10)** – dùng chung cho server và (bản sao thuật toán bằng JS) cho huy hiệu xanh/đỏ:
```csharp
public static IReadOnlyList<string> CheckCoverage(IEnumerable<(int Start, int End)> set)
{
    var errors = new List<string>();
    var cursor = 360;
    foreach (var r in set.OrderBy(x => x.Start))
    {
        if (r.Start < 360 || r.End > 1440) errors.Add("Khung giá nằm ngoài 06:00–24:00.");
        if (r.Start < cursor) errors.Add($"Chồng lấn tại {Fmt(r.Start)}.");
        else if (r.Start > cursor) errors.Add($"Thiếu khung {Fmt(cursor)}–{Fmt(r.Start)}.");
        cursor = Math.Max(cursor, r.End);
    }
    if (cursor < 1440) errors.Add($"Thiếu khung {Fmt(cursor)}–24:00.");
    return errors;
}
```
`ReplacePriceSetAsync(dayType, rules)`: kiểm `CheckCoverage` rỗng → một giao dịch xóa bộ cũ, thêm bộ mới, ghi audit cũ/mới, xóa cache bảng giá (cache 60 giây).

### 6.4. `BranchCourtService` và `UserService` – phạm vi theo chi nhánh
Một điểm kiểm quyền duy nhất, dùng lại ở mọi service:
```csharp
public static class BranchScope
{
    public static void EnsureBranchAccess(this ICurrentUser u, int branchId)
    {
        if (u.Role == Role.Admin) return;
        if (u.Role is Role.Manager or Role.Staff && u.BranchId == branchId) return;
        throw new ForbiddenException("Không có quyền với chi nhánh này.");
    }

    public static IQueryable<Booking> ScopedTo(this IQueryable<Booking> q, ICurrentUser u) => u.Role switch
    {
        Role.Admin    => q,
        Role.Manager or Role.Staff => q.Where(b => b.Court.BranchId == u.BranchId),
        Role.Customer => q.Where(b => b.CustomerId == u.CustomerId),
        _             => q.Where(_ => false)
    };
}
```
Mọi truy vấn đọc đơn **bắt buộc** đi qua `ScopedTo`; test `ScopeCoverageTests` quét mọi phương thức public đọc `Bookings` để bảo đảm chúng gọi `ScopedTo` (hoặc có chú thích miễn trừ). `UserService`: Manager chỉ thao tác `Role == Staff && BranchId == u.BranchId`; kiểm bất biến "còn ít nhất một Admin hoạt động" trong giao dịch (FR-USR-05).

### 6.5. `FixedScheduleService` – lịch cố định 4 tuần
1. Từ `StartDate`, tìm ngày đầu có đúng thứ; sinh 4 ngày ứng viên cách nhau 7 ngày.
2. Mở **một** giao dịch Serializable cho cả lô.
3. Với từng ngày: `ValidateTime` → kiểm trùng → `GapRule` → định giá (theo hạng thẻ **tại thời điểm tạo**). Ngày lỗi ghi vào `Skipped` kèm mã lỗi; ngày hợp lệ thêm đơn `Pending`, `BookingType = Fixed`.
4. Không có ngày hợp lệ → `FIX_ALL_CONFLICT`, không lưu `FixedSchedule`; ngược lại lưu `FixedSchedule` (cập nhật `EndDate`) và các đơn.
5. Chống trùng khi chạy lại: chỉ mục `UQ(FixedScheduleId, StartTime)`; loại các ngày đã có đơn thuộc lịch này.

`CancelAsync` (BR-19): trong giao dịch, với mọi đơn có `StartTime > now` và `Status ∈ {Pending, Confirmed}` chạy luồng hủy chuẩn (hoàn cọc BR-14 **từng đơn**), đặt `IsActive = false`; đơn quá khứ/`CheckedIn`/`Completed` giữ nguyên.

### 6.6. Vòng đời đơn và thanh toán
**Máy trạng thái thuần** (một nguồn sự thật cho bảng 6.2 SRS; test ma trận 6×6):
```csharp
public static class BookingStateMachine
{
    private static readonly Dictionary<BookingStatus, BookingStatus[]> Allowed = new()
    {
        [BookingStatus.Pending]   = new[] { BookingStatus.Confirmed, BookingStatus.Cancelled },
        [BookingStatus.Confirmed] = new[] { BookingStatus.Pending, BookingStatus.CheckedIn, BookingStatus.Cancelled, BookingStatus.NoShow },
        [BookingStatus.CheckedIn] = new[] { BookingStatus.Completed },
        [BookingStatus.Completed] = Array.Empty<BookingStatus>(),
        [BookingStatus.Cancelled] = Array.Empty<BookingStatus>(),
        [BookingStatus.NoShow]    = Array.Empty<BookingStatus>(),
    };
    public static bool CanMove(BookingStatus from, BookingStatus to) => Allowed[from].Contains(to);
}
```
**Tính hoàn cọc (BR-14)**:
```csharp
public static decimal RefundableDeposit(Booking b, DateTime now, int freeCancelHours)
{
    var deposit = b.Payments.Where(p => p.PaymentType == PaymentType.Deposit).Sum(p => p.Amount)
                - b.Payments.Where(p => p.PaymentType == PaymentType.Refund).Sum(p => p.Amount);
    return (b.StartTime - now) >= TimeSpan.FromHours(freeCancelHours) ? Math.Max(0, deposit) : 0;
}
```
**`PaymentService.RecordAsync`** (trong giao dịch, có `RowVersion` để hai nhân viên cùng thao tác một đơn không ghi đè nhau – mục 9.4):
1. `IdempotencyKey` đã tồn tại → trả lại kết quả cũ.
2. Tải đơn qua `ScopedTo`; kiểm trạng thái hợp lệ (`Deposit` chỉ khi `Pending`; `Final` chỉ khi `CheckedIn`; `Refund` chỉ từ luồng hủy hoặc `AdjustAsync`).
3. Kiểm `0 < Amount ≤ phần còn thiếu` (`PAY_EXCEEDS`).
4. Thêm `Payment`, `PaidAmount = ΣDeposit + ΣFinal − ΣRefund`.
5. `Deposit` đạt `DepositAmount` → `Confirmed` (BR-12). `Final` đạt `FinalAmount` → `Completed` + `LoyaltyService.Award` **cùng giao dịch** (BR-13/15/16).
6. Audit; `SaveChanges`; commit; phát realtime. Va chạm `RowVersion` → báo "Đơn vừa được cập nhật bởi người khác, vui lòng tải lại".

Luồng chuyển khoản tự động dùng **đúng** logic này qua `RecordSystemAsync` (mục 18.7) – không có đường ghi thanh toán thứ hai.

**Bất biến cần test**: `PaidAmount == ΣDeposit + ΣFinal − ΣRefund`; đơn chuyển sang `Completed` phải có `PaidAmount ≥ FinalAmount` tại thời điểm hoàn tất; điều chỉnh sau đó có audit; đơn `Cancelled` đã hoàn cọc có `PaidAmount = 0`; không có hai `Payment` cùng `IdempotencyKey`.

### 6.7. Hội viên và điểm thưởng
```csharp
public async Task AwardAsync(AppDbContext db, Booking b, CancellationToken ct)
{
    var points = (int)Math.Floor(b.PaidAmount / 10000m);                          // BR-15
    if (points <= 0 || await db.PointTransactions.AnyAsync(p => p.BookingId == b.Id && p.Points > 0, ct)) return;   // đúng một lần

    var customer = await db.Customers.Include(c => c.MembershipTier).FirstAsync(c => c.Id == b.CustomerId, ct);
    customer.TotalPoints += points;
    db.PointTransactions.Add(new PointTransaction { CustomerId = customer.Id, BookingId = b.Id, Points = points,
                                                    Reason = $"Hoàn tất đơn {b.BookingCode}", CreatedAt = _clock.Now });

    var best = await db.MembershipTiers.Where(t => t.MinPoints <= customer.TotalPoints)
                                       .OrderByDescending(t => t.MinPoints).FirstAsync(ct);   // BR-16
    if (best.MinPoints > customer.MembershipTier.MinPoints) customer.MembershipTierId = best.Id;   // chỉ tăng (A-08)
}
```
Hàm này **không** gọi `SaveChanges` – người gọi (giao dịch thanh toán) lưu một lần để bảo đảm nguyên tử; `UQ_Points_Booking` là lớp bảo vệ cuối chống cộng điểm hai lần.

**BR-17 – không cộng điểm khi Hủy/NoShow và ghi điểm âm khi điều chỉnh**:
- `AwardAsync` chỉ được gọi từ luồng sang `Completed`; luồng `Cancel` và `NoShow` (kể cả worker BR-23) **không** gọi. Test: hủy hoặc NoShow → `PointTransactions` không phát sinh bản ghi.
- Khi đơn đã `Completed`, đã cộng điểm mà sau đó bị điều chỉnh giảm/hoàn trả (`PaymentService.AdjustAsync`), cùng giao dịch gọi `ReverseAsync(db, booking, giảm)`: ghi một `PointTransaction` **điểm âm** `chênh lệch giữa điểm mục tiêu tính lại từ tiền thực trả và điểm ròng đã cấp`, gắn `BookingId`, `Reason` nêu khoản điều chỉnh, trừ `TotalPoints` (không dưới 0).
- `UQ_Points_Booking` chỉ áp cho điểm **dương** nên không chặn bản ghi âm; mỗi lần điều chỉnh tạo một bản ghi riêng.
- Hạng thẻ không tự hạ khi điểm bị trừ (A-08, D-06).

## 7. Thiết kế tầng Web

### 7.1. Controller, route và chính sách
Dùng attribute routing. **Mặc định mọi endpoint yêu cầu đăng nhập** (`FallbackPolicy`); trang công khai ghi rõ `[AllowAnonymous]`.

| Controller | Route gốc | Chính sách | Ghi chú |
|---|---|---|---|
| `HomeController` | `/`, `/prices` | `AllowAnonymous` | Trang chủ, bảng giá công khai |
| `AccountController` | `/account/*` | Đăng nhập/đăng ký: `AllowAnonymous`; còn lại: đã đăng nhập | Rate limit `login`, `register` |
| `ScheduleController` (Ops) | `/ops/schedule` | `Operations` | Trang chứa lưới; dữ liệu qua `/api/schedule` |
| `BookingsController` (Ops) | `/ops/bookings/*` | `Operations` | Danh sách, chi tiết, hành động (POST) |
| `FixedSchedulesController` | `/ops/fixed-schedules` | `Operations` | – |
| `CustomersController` (Ops) | `/ops/customers` | `Operations` | Gợi ý trả JSON |
| `InvoicesController` | `/ops/invoices/{bookingId}` | `Operations` | Trang in |
| `BranchesController` (Manage) | `/manage/branches` | `Admin` | Gồm cấu hình tài khoản nhận tiền |
| `CourtsController`, `UsersController` | `/manage/courts`, `/manage/users` | `ManagerUp` | Service lọc theo chi nhánh |
| `PriceRulesController`, `TiersController`, `SettingsController`, `AuditLogsController` | `/manage/*` | `Admin` | – |
| `BankTransactionsController` | `/manage/bank-transactions` | `ManagerUp` | Manager chỉ chi nhánh mình |
| `ReportsController` | `/reports`, `/reports/data/*` | `ManagerUp` | JSON cho Chart.js |
| `PortalController` | `/portal/*` | `Customer` | Chống IDOR bằng `ScopedTo` |
| `BankWebhookController` | `/webhooks/bank/{provider}` | `AllowAnonymous` + khóa API | Mục 18.6 |
| `ApiController` (JSON) | `/api/*` | Theo từng endpoint | Mục 7.8 |
| `ErrorController` | `/error/{code}` | `AllowAnonymous` | – |

### 7.2. Mẫu xử lý form (Post-Redirect-Get)
CRUD danh mục dùng form truyền thống: (1) `GET` hiển thị form (ViewModel gồm dữ liệu + danh sách chọn); (2) `POST` → FluentValidation tự chạy → `ModelState` lỗi trả lại view (giữ dữ liệu); (3) gọi service, `Result` lỗi → `ModelState.AddModelError(field, message)`; (4) thành công → `TempData["Toast"]` rồi `RedirectToAction`. Danh sách phân trang phía server (`PagedResult<T>`, 20 dòng/trang), tham số lọc trên query string; **không** nhận tham số phạm vi chi nhánh từ query nếu người dùng không phải Admin.

### 7.3. Layout, menu, thông báo, xác nhận
- `_Layout.cshtml` + `_Sidebar.cshtml`: menu dựng theo `User.IsInRole(...)`. *Ẩn menu chỉ là trải nghiệm, không thay phân quyền.* Huy hiệu số giao dịch đối soát tồn đọng cho Manager/Admin.
- `_Toast.cshtml`: đọc `TempData["Toast"]`, Bootstrap Toast, vùng `aria-live="polite"`, tự ẩn sau 5 giây (lỗi giữ lâu hơn).
- Xác nhận phá hủy: `data-confirm="Hủy đơn BK…? Bạn sẽ mất cọc 60.000 ₫"`; `confirm-modal.js` chặn gửi, mở modal, gửi khi đồng ý. Nội dung xác nhận **do server sinh** (số tiền hoàn/mất tính bằng `RefundableDeposit`).
- Nút gửi: `data-busy-text="Đang xử lý…"`, vô hiệu sau lần bấm đầu (FR-PAY-02).
- `CultureInfo("vi-VN")` cố định; tiền hiển thị bằng helper `Money.Format(decimal)` → `1.234.000 ₫`.

### 7.4. Lưới lịch sân (`/ops/schedule`)
**Hợp đồng dữ liệu** `GET /api/schedule?branchId=1&date=2026-11-25` (Operations; server tự khóa `branchId`):
```json
{
  "branchId": 1, "date": "2026-11-25",
  "openMinute": 360, "closeMinute": 1440, "slotMinutes": 30,
  "serverNow": "2026-11-25T14:07:00", "rev": "638999999999999999",
  "courts": [ { "id": 11, "name": "Sân 1", "type": "Standard" } ],
  "bookings": [
    { "id": 501, "code": "BK20261125-001", "courtId": 11,
      "startSlot": 20, "spanSlots": 4, "status": "Confirmed",
      "customer": "Nguyễn Văn An", "phone": "0901234567",
      "final": 198000, "paid": 60000, "version": "AAAAAAAAB9E=" }
  ]
}
```
`startSlot = (startMinute − 360) / 30`; `spanSlots = duration / 30`. Một truy vấn lấy sân + đơn trong ngày (loại `Cancelled`), chiếu thẳng sang DTO để tránh N+1 và giữ p95 ≤ 300 ms. `rev` = giá trị lớn nhất của `UpdatedAt/CreatedAt` trong ngày; client gửi `If-None-Match` để nhận `304` khi không đổi.

**Dựng lưới**: CSS Grid thuần; khối booking đặt bằng `grid-row: start / span n`.
```css
.sg { display: grid; position: relative;
      grid-template-columns: 64px repeat(var(--courts), minmax(112px, 1fr));
      grid-template-rows: 40px repeat(36, 28px); overflow: auto; max-height: calc(100vh - 160px); }
.sg-head  { position: sticky; top: 0; z-index: 3; }
.sg-time  { position: sticky; left: 0; z-index: 2; }
.st-Pending   { --c: #F59E0B; }  .st-Confirmed { --c: #2563EB; }  .st-CheckedIn { --c: #10B981; }
.st-Completed { --c: #6B7280; }  .st-NoShow    { --c: #EF4444; }
.sg-booking { background: var(--c); color: #fff; border: 0; border-radius: 6px; margin: 1px; text-align: left; }
.sg-past    { background: repeating-linear-gradient(45deg, transparent 0 6px, rgba(0,0,0,.04) 6px 12px); }
```
**Mô-đun JS** (ES module, không script inline – tuân CSP):
```js
// wwwroot/js/schedule-grid.js
const SLOTS = 36;
export function createScheduleGrid(root, { branchId, getDate, onEmpty, onBooking }) {
  let state = null, ctl = null;

  async function load() {
    ctl?.abort(); ctl = new AbortController();
    const res = await fetch(`/api/schedule?branchId=${branchId}&date=${getDate()}`,
                            { signal: ctl.signal, headers: { Accept: 'application/json' } });
    if (!res.ok) throw new Error('schedule ' + res.status);
    state = await res.json();
    render();
  }

  function render() {
    root.replaceChildren();                                    // không dùng innerHTML với dữ liệu người dùng
    root.style.setProperty('--courts', state.courts.length);   // CSSOM được phép dưới CSP
    const col = new Map(state.courts.map((c, i) => [c.id, i + 2]));
    state.courts.forEach(c => root.append(cell('sg-head', c.name, col.get(c.id), 1)));
    for (let s = 0; s < SLOTS; s++) {
      const minute = state.openMinute + s * state.slotMinutes;
      root.append(cell('sg-time', fmt(minute), 1, s + 2));
      for (const c of state.courts) {
        const d = cell('sg-cell', '', col.get(c.id), s + 2);
        d.dataset.court = c.id; d.dataset.slot = s; d.tabIndex = -1;
        if (isPast(state, s)) d.classList.add('sg-past');
        root.append(d);
      }
    }
    for (const b of state.bookings) {
      const el = cell(`sg-booking st-${b.status}`, `${b.code} · ${b.customer}`, col.get(b.courtId), `${b.startSlot + 2} / span ${b.spanSlots}`, 'button');
      el.dataset.id = b.id;
      root.append(el);
    }
  }

  root.addEventListener('click', e => {
    const b = e.target.closest('[data-id]');
    if (b) return onBooking(+b.dataset.id);
    const c = e.target.closest('.sg-cell');
    if (c && !c.classList.contains('sg-past')) onEmpty(+c.dataset.court, +c.dataset.slot);
  });
  return { load };
}
```
(`cell()` tạo phần tử, gán `textContent`, `style.gridColumn/gridRow` bằng CSSOM; `isPast` so với `serverNow`, **không** dùng giờ máy khách.)

| Hành vi | Chi tiết |
|---|---|
| Nhấp ô trống | Mở offcanvas `/ops/bookings/new?court=11&slot=20` (partial HTML do server dựng) |
| Nhấp khối booking | Tải `/ops/bookings/{id}/panel`; nút hành động do server quyết định theo trạng thái + vai trò |
| Xem trước giá | `booking-form.js` gọi `POST /api/pricing/preview` (debounce 250 ms, hủy request cũ bằng `AbortController`) |
| Phím tắt | ← → đổi ngày, `T` về hôm nay; ô/khối nhận focus bằng Tab, Enter mở (NFR-USA-01) |
| Mất kết nối | Banner "Đang ngoại tuyến – dữ liệu có thể cũ" + polling 15 giây (mục 10.2) |
| Tablet | Cuộn ngang trong khung `.sg`, cột giờ và hàng sân dính |

### 7.5. Màn hình bảng giá (`/manage/price-rules`)
Soạn thảo **cục bộ** cho một loại ngày; `price-editor.js` chạy lại `CheckCoverage` (cùng logic C#, có test đối chiếu chéo trên bộ dữ liệu chung) và hiện huy hiệu **xanh/đỏ** kèm khoảng hở/chồng lấn. "Lưu bộ giá" gửi toàn bộ danh sách; server kiểm lại và thay thế nguyên tử (mục 6.3). Nút lưu khóa khi huy hiệu đỏ, nhưng **server vẫn là nơi quyết định**. Cảnh báo "Thay đổi chỉ áp dụng cho đơn tạo từ bây giờ" (FR-PRC-04).

### 7.6. Cổng khách hàng (`/portal/*`)
| Bước | Màn hình | Ghi chú thiết kế |
|---|---|---|
| 1 | Tìm sân: chi nhánh, ngày, giờ bắt đầu, thời lượng | Mobile-first, tối đa 4 trường |
| 2 | Danh sách sân trống (thẻ) | Tên sân, loại, giá sau chiết khấu, tiền cọc; không có sân → gợi ý 3 khung gần nhất |
| 3 | Xác nhận đặt + chọn cách cọc | Chi tiết giá theo block, điều khoản hủy 24 giờ; lựa chọn "Chuyển khoản ngân hàng" / "Thanh toán tại quầy" |
| 4 | **Trang thanh toán** (nếu chuyển khoản) | Mã VietQR, số tiền, nội dung = PayRef, tài khoản nhận, đếm ngược, tự cập nhật trạng thái (mục 18.8) |
| 5 | Đơn của tôi | Lọc theo trạng thái; nút Hủy/Đổi lịch chỉ hiện khi hợp lệ |

Mọi `{id}` đi qua `ScopedTo(Customer)` ⇒ đơn của người khác trả `404` (không `403`). Cổng khách **không** nhận `customerId` từ client ở bất kỳ endpoint nào.

### 7.7. Ràng buộc giao diện do CSP
`style-src 'self'` và `script-src 'self'` (mục 8.5): không dùng `style="..."` và `onclick="..."` trong HTML; màu trạng thái dùng class; vị trí động đặt bằng CSSOM trong JS; mọi script là file tĩnh trong `wwwroot/js`. Bootstrap, Chart.js, SignalR client **tự host** trong `wwwroot/lib` (không CDN). Mã QR do server trả PNG cùng nguồn nên không cần nới `img-src`.

### 7.8. Hợp đồng API JSON và ánh xạ lỗi
| Endpoint | Method | Vai trò | Mục đích |
|---|---|---|---|
| `/api/schedule` | GET | Operations | Dữ liệu lưới (7.4) |
| `/api/pricing/preview` | POST | Operations, Customer | Xem trước giá, **không ghi DB** |
| `/api/availability` | GET | Operations, Customer | Sân trống theo khung giờ |
| `/api/customers/search?q=` | GET | Operations | Gợi ý khách (≤ 10), che bớt SĐT trong log |
| `/ops/bookings` | POST | Operations | Tạo đơn tại quầy |
| `/ops/bookings/walk-in` | POST | Operations | Nhận sân nhanh |
| `/ops/bookings/{id}/payments` | POST | Operations | Ghi thanh toán (có `idempotencyKey`) |
| `/ops/bookings/{id}/check-in` | POST | Operations | Check-in |
| `/ops/bookings/{id}/cancel`, `/reschedule` | POST | Operations, Customer | Hủy (+ hoàn cọc), đổi lịch |
| `/portal/bookings/{id}/qr.png` | GET | Customer | Mã VietQR của đơn mình |
| `/portal/bookings/{id}/payment-status` | GET | Customer | Trạng thái thanh toán (polling) |
| `/reports/data/{kpi, daily, branches, courts, top-customers}` | GET | ManagerUp | Dữ liệu cho Chart.js |
| `/webhooks/bank/{provider}` | POST | Khóa API | Thông báo chuyển khoản (mục 18.6) |

Mọi request ghi dùng cookie đều mang token chống CSRF qua header `RequestVerificationToken` (từ thẻ meta, nạp bởi `http.js`).

**Ánh xạ `Result` → HTTP** (một hàm `Problem(Result)` dùng chung):
| Mã lỗi nghiệp vụ | HTTP | Ghi chú |
|---|---|---|
| `VAL_*`, `BKG_OUTSIDE_HOURS/INVALID_MINUTE/DURATION_*/PAST/GAP_30`, `PRC_*`, `PAY_EXCEEDS`, `FIX_ALL_CONFLICT` | 422 | Lỗi dữ liệu/nghiệp vụ, có `field` nếu gắn được với trường |
| `BKG_OVERLAP`, `BKG_CONCURRENCY`, `BKG_INVALID_STATE`, va chạm `RowVersion`, `CUS_PHONE_DUP` | 409 | Xung đột trạng thái – client làm mới |
| `BKG_FORBIDDEN`/`ForbiddenException` | 403 | Ghi audit |
| Không tìm thấy hoặc ngoài phạm vi sở hữu | 404 | – |
| `RATE_LIMITED` | 429 | Kèm `Retry-After` |
| Ngoại lệ không lường | 500 | `ProblemDetails` chung, **không** lộ chi tiết, có `traceId` |

```json
{ "type": "urn:bcms:error:BKG_GAP_30", "title": "Khoảng trống 30 phút", "status": 422,
  "detail": "Lịch đặt này để lại khoảng trống 30 phút không thể sử dụng...",
  "code": "BKG_GAP_30", "field": "end", "traceId": "00-4bf9…" }
```

## 8. Thiết kế bảo mật

### 8.1. Đăng nhập
```csharp
[HttpPost("account/login"), AllowAnonymous, ValidateAntiForgeryToken, EnableRateLimiting("login")]
public async Task<IActionResult> Login(LoginVm vm, string? returnUrl, CancellationToken ct)
{
    var r = await _auth.LoginAsync(vm.Username, vm.Password, ClientIp(), ct);
    if (!r.IsSuccess) { ModelState.AddModelError(string.Empty, r.Error!.Message); return View(vm); }

    var u = r.Data!;
    var claims = new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, u.Id.ToString()), new(ClaimTypes.Name, u.Username),
        new(ClaimTypes.Role, u.Role.ToString()), new("stamp", u.SecurityStamp)
    };
    if (u.BranchId is int b)   claims.Add(new("branch", b.ToString()));
    if (u.CustomerId is int c) claims.Add(new("customer", c.ToString()));

    var persistent = vm.RememberMe && u.Role == Role.Customer;                 // FR-AUTH-11
    await HttpContext.SignInAsync(
        new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
        new AuthenticationProperties { IsPersistent = persistent, ExpiresUtc = persistent ? DateTimeOffset.UtcNow.AddDays(14) : null });

    if (u.MustChangePassword) return RedirectToAction(nameof(Password));
    return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : HomeFor(u.Role));   // chống open redirect
}
```
**`AuthService.LoginAsync`**: (1) tìm người dùng theo tên (không phân biệt hoa thường); (2) **không tồn tại** → vẫn chạy một lần `BCrypt.Verify` với băm giả để thời gian phản hồi không lộ tài khoản có hay không, trả `AUTH_INVALID`; (3) đang trong `LockoutEnd` → `AUTH_LOCKED`; (4) `IsActive = false` → `AUTH_INVALID` (thông điệp chung, ghi audit nội bộ); (5) sai mật khẩu → tăng `FailedLoginCount` bằng một câu lệnh nguyên tử (`ExecuteUpdateAsync`), đạt `LoginMaxAttempts` → đặt `LockoutEnd`, đặt lại bộ đếm, audit; (6) đúng → đặt lại bộ đếm, ghi `LastLoginAt`, audit; nếu `BCrypt.NeedsRehash` thì băm lại và lưu.

### 8.2. Cookie phiên và vô hiệu phiên
```csharp
public static void Configure(CookieAuthenticationOptions o)
{
    o.Cookie.Name = "__Host-bcms";                       // tiền tố __Host- bắt buộc Secure + Path=/ + không Domain
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.LoginPath = "/account/login";
    o.AccessDeniedPath = "/error/403";
    o.ExpireTimeSpan = TimeSpan.FromHours(2);            // vai trò vận hành: hết hạn trượt 2 giờ không hoạt động
    o.SlidingExpiration = true;
    o.Events.OnValidatePrincipal = async ctx =>
    {
        var users = ctx.HttpContext.RequestServices.GetRequiredService<IUserSessionValidator>();
        if (!await users.IsStillValidAsync(ctx.Principal!))      // so IsActive + SecurityStamp (cache 60 giây)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync();
        }
    };
}
```
`SecurityStamp` được **đổi** khi: đổi/đặt lại mật khẩu, khóa tài khoản, đổi vai trò/chi nhánh. Bộ đệm 60 giây bảo đảm "phiên vô hiệu trong ≤ 60 giây" (FR-AUTH-04). `DataProtectionKeys` lưu trong DB để khóa không mất khi khởi động lại.

### 8.3. Chính sách mật khẩu
- Đăng ký/đổi mật khẩu: ≥ 8 ký tự, có chữ và số, không trùng tên đăng nhập; tối đa 72 byte (giới hạn của BCrypt – báo rõ thay vì cắt ngầm).
- BCrypt work factor cấu hình được (mặc định 12); đo thời gian băm ≈ 200–300 ms trên máy chủ thật để chọn giá trị.
- Mật khẩu tạm do Admin/Manager cấp: sinh bằng `RandomNumberGenerator`, hiển thị đúng một lần, bật bắt buộc đổi (FR-AUTH-09, FR-USR-04).
- Tài khoản mẫu `123456` chỉ tồn tại ở Dev/Staging (mục 5.6).

### 8.4. Phân quyền
```csharp
public static class Policies
{
    public const string Admin = "Admin", ManagerUp = "ManagerUp", Operations = "Operations", Customer = "Customer";
}

public static void Configure(AuthorizationOptions o)
{
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();   // mặc định: phải đăng nhập
    o.AddPolicy(Policies.Admin,      p => p.RequireRole("Admin"));
    o.AddPolicy(Policies.ManagerUp,  p => p.RequireRole("Admin", "Manager"));
    o.AddPolicy(Policies.Operations, p => p.RequireRole("Admin", "Manager", "Staff"));
    o.AddPolicy(Policies.Customer,   p => p.RequireRole("Customer"));
}
```
**Ba lớp thực thi** (khớp SRS mục 10): (1) ẩn menu/nút; (2) `[Authorize(Policy = …)]`; (3) kiểm tra lại trong service (`EnsureBranchAccess`, `ScopedTo`, `ForbiddenException`). `ICurrentUser` dựng từ claim của **request hiện tại**:
```csharp
public sealed class HttpContextCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal P => accessor.HttpContext?.User ?? new ClaimsPrincipal();
    public bool IsAuthenticated => P.Identity?.IsAuthenticated == true;
    public int Id => int.Parse(P.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public string Username => P.Identity!.Name!;
    public Role Role => Enum.Parse<Role>(P.FindFirstValue(ClaimTypes.Role)!);
    public int? BranchId => int.TryParse(P.FindFirstValue("branch"), out var b) ? b : null;
    public int? CustomerId => int.TryParse(P.FindFirstValue("customer"), out var c) ? c : null;
}
```
Trong worker nền (không có `HttpContext`) dùng `SystemUser : ICurrentUser` (Role = Admin, Username = `system`) và ghi audit rõ ràng.

**Kiểm thử phân quyền tự động** (`AuthorizationMatrixTests`): (a) duyệt `EndpointDataSource`, khẳng định **mọi** endpoint có `[Authorize(Policy)]` hoặc `[AllowAnonymous]` tường minh; (b) bảng RBAC SRS mục 10 (19 dòng × 4 vai trò) gọi endpoint đại diện với cookie của từng vai trò qua `WebApplicationFactory`; (c) IDOR: khách A truy cập `{id}` của khách B ở **mọi** route portal; (d) Manager đổi `branchId` trên mọi route có tham số này.

### 8.5. CSRF, XSS, tiêu đề bảo mật
- **CSRF**: `AutoValidateAntiforgeryTokenAttribute` toàn cục; AJAX gửi header `RequestVerificationToken`; `SameSite=Lax` là lớp thứ hai; đăng xuất bằng `POST`. Webhook không dùng cookie nên `[IgnoreAntiforgeryToken]` và xác thực bằng khóa.
- **XSS**: Razor mã hóa mặc định; cấm `Html.Raw` với dữ liệu người dùng; JS dùng `textContent`/`replaceChildren`, không `innerHTML`; dữ liệu sang JS qua `data-*` hoặc JSON, không nhúng vào `<script>`.
- **Tiêu đề** (`SecurityHeadersMiddleware`):
```
Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:;
    font-src 'self'; connect-src 'self' wss://{host}; frame-ancestors 'none'; base-uri 'self'; form-action 'self'
Strict-Transport-Security: max-age=31536000; includeSubDomains
X-Content-Type-Options: nosniff
Referrer-Policy: strict-origin-when-cross-origin
Permissions-Policy: camera=(), microphone=(), geolocation=()
Cache-Control: no-store            (trang đã đăng nhập và mọi JSON API)
```
- **Open redirect**: chỉ `LocalRedirect` / `Url.IsLocalUrl`.

### 8.6. Giới hạn tần suất
```csharp
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(Ip(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("register", ctx => RateLimitPartition.GetFixedWindowLimiter(Ip(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromHours(1) }));
    o.AddPolicy("booking-write", ctx => RateLimitPartition.GetFixedWindowLimiter(UserKey(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("webhook", ctx => RateLimitPartition.GetFixedWindowLimiter(Ip(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
});
```
Phía sau Nginx/IIS phải bật `UseForwardedHeaders` (đặt **đầu tiên**, khai báo `KnownProxies`) để `Ip(ctx)` là IP thật; nếu không mọi người dùng chung một IP và bị chặn lẫn nhau.

### 8.7. Bí mật, cấu hình, quyền CSDL
- Chuỗi kết nối, khóa webhook, mật khẩu SMTP, `SEED_ADMIN_PASSWORD`: biến môi trường hoặc User Secrets; không commit; `appsettings.json` chỉ chứa giá trị không nhạy cảm.
- Hai tài khoản SQL: **ứng dụng** (`SELECT/INSERT/UPDATE` trên bảng cần thiết; **không** `DELETE` với `Customers`, `Bookings`, `Payments`, `BankTransactions`; không DDL) và **migration** (quyền DDL, chỉ dùng khi triển khai).
- Cổng 1433 chỉ mở cho máy chủ ứng dụng; `TrustServerCertificate=True` **chỉ** ở Development.

### 8.8. Audit
`IAuditWriter.WriteAsync(db, action, entity, ct)` thêm `AuditLog` vào **cùng `DbContext`/giao dịch** của nghiệp vụ nên không có hành động thành công mà thiếu audit (hoặc ngược lại). Nội dung: người dùng, vai trò, chi nhánh, IP, `CorrelationId`, giá trị cũ/mới JSON đã **loại trường nhạy cảm** (`PasswordHash`, `SecurityStamp`, khóa API). Hành động bị từ chối quyền và đăng nhập thất bại cũng được ghi. Log ứng dụng che bớt SĐT/email (`090****567`).

## 9. Đồng thời và giao dịch

### 9.1. Kịch bản
| Kịch bản | Rủi ro | Biện pháp |
|---|---|---|
| Hai người cùng đặt một ô sân | Đặt trùng (phantom insert) | Serializable + chỉ mục phạm vi (9.2) |
| Hai nhân viên cùng thu tiền/đổi trạng thái một đơn | Ghi đè mất dữ liệu | `RowVersion` (9.4) |
| Bấm đúp / F5 sau POST | Thu tiền hai lần | `IdempotencyKey` + chặn nút (9.4) |
| Worker nền / webhook và người dùng cùng đổi một đơn | Chuyển trạng thái sai | Cập nhật có điều kiện trạng thái; khóa dòng đơn (10.1, 18.7) |
| Hai khách cùng đặt, sinh `BookingCode` | Trùng mã | Index duy nhất + giao dịch + retry (9.5) |
| Webhook gửi lại / hai thông báo cùng PayRef | Ghi nhận tiền hai lần | `UQ(Provider, ProviderTxnId)` + `UPDLOCK` (18.7) |

### 9.2. Serializable và khóa phạm vi
Ở mức **Serializable**, SQL Server giữ *khóa phạm vi khóa chỉ mục* (key-range lock) trên mọi khoảng truy vấn đã đọc nên người khác không thể **chèn** đơn mới vào khoảng đó đến khi giao dịch kết thúc – chặn phantom. Để khóa **hẹp** (một sân, một ngày) thay vì khóa cả bảng:
1. Có chỉ mục `IX_Bookings_Court_Start (CourtId, StartTime)`.
2. Truy vấn lọc đúng hai cột đó (`CourtId = @c AND StartTime >= @day AND StartTime < @day+1`), kế hoạch là **Index Seek**.
3. Giao dịch ngắn: dữ liệu tham chiếu (giá, cài đặt, khách) đọc **trước** khi mở giao dịch.
4. Không gọi dịch vụ ngoài (email, SignalR) bên trong giao dịch.

Kiểm chứng khi phát triển: chạy hai phiên song song, xem `sys.dm_tran_locks` (kỳ vọng `KEY` mode `RangeS-S` theo sân, không có khóa `OBJECT`/`TAB` mức S kéo dài) và `Actual Execution Plan`.

### 9.3. Chạy giao dịch với thử lại
Dùng EF execution strategy với tối đa 3 lần retry và DbContext mới mỗi attempt. Mở transaction bên trong delegate; truy vấn lại mọi entity, quyền, trạng thái, giá và thời gian cần thiết. Không giữ tracked entity từ lần trước; rollback khi Result lỗi. Dùng request idempotency và kiểm chứng commit không rõ kết quả trước khi retry. Không gửi SignalR/email trong transaction.

Mọi đường ghi booking/tiền dùng thứ tự khóa thống nhất: customer (nếu ảnh hưởng giới hạn/điểm), court-date (sắp xếp nếu nhiều), booking ID, bank transaction/refund theo ID. Nếu cần khóa giao dịch ngân hàng trước, tách bước claim ngắn không giữ khóa qua transaction nghiệp vụ. Serializable bảo vệ truy vấn lịch, index theo court/start; retry deadlock 1205 và kiểm thử trên SQL thật. Không tuyên bố sp_getapplock loại bỏ hoàn toàn deadlock.

### 9.4. Khóa lạc quan và chống gửi trùng
- `Booking.RowVersion` đưa vào ViewModel dạng ẩn và DTO (`version`). Khi POST hành động (thu tiền, check-in, hủy, đổi lịch), server so sánh; sai khác → `DbUpdateConcurrencyException` → `409` "Đơn vừa được cập nhật bởi người khác, vui lòng tải lại" kèm trạng thái mới.
- `IdempotencyKey`: trang chi tiết sinh một GUID mỗi lần hiển thị form thu tiền, gửi kèm POST; `UQ_Payments_Idem` bảo đảm tối đa một `Payment`/khóa; gửi lại cùng khóa trả kết quả lần đầu (HTTP 200, `replayed: true`). JS vô hiệu nút sau lần bấm đầu.
- `PaidAmount` luôn được tính lại từ tổng `Payments` trong cùng giao dịch, không cộng dồn mù.

### 9.5. Sinh `BookingCode`
Trong giao dịch tạo đơn: lấy mã lớn nhất có tiền tố `BK{yyyyMMdd}-` (theo ngày chơi – A-07), tăng 1, định dạng `D3`. `UQ(BookingCode)` là lưới an toàn; nếu va chạm, một bên vi phạm unique hoặc deadlock và được thử lại bởi 9.3. Quy mô dự kiến đủ cho cách này; nếu lên tải cao thì chuyển sang bảng `DailyCounters (Day, Last)` cập nhật bằng `UPDLOCK`.

### 9.6. Kiểm chứng đồng thời (NFR-REL-03)
`ConcurrencyTests` chạy trên **SQL Server thật qua Testcontainers**:
1. 50 rồi 1.000 tác vụ song song cùng đặt sân 11, 10:00–11:00 → **đúng 1** thành công, còn lại `BKG_OVERLAP` hoặc `BKG_CONCURRENCY`.
2. 200 tác vụ đặt các khung **khác nhau** trên cùng sân → tất cả thành công nếu không chồng lấn/Gap (kiểm khóa không quá rộng, đo thời gian).
3. Bất biến cuối mỗi test (phải trả 0 dòng):
```sql
SELECT a.Id, b.Id
FROM dbo.Bookings a JOIN dbo.Bookings b
  ON a.CourtId = b.CourtId AND a.Id < b.Id AND a.StartTime < b.EndTime AND b.StartTime < a.EndTime
WHERE a.Status <> 'Cancelled' AND b.Status <> 'Cancelled';
```
4. Hai nhân viên thu tiền cùng một đơn cùng lúc → đúng một `Payment`, bên kia nhận `409`.
5. Gửi 20 lần cùng `IdempotencyKey` → đúng một `Payment`.

## 10. Tác vụ nền và đồng bộ thời gian thực

### 10.1. `BookingMaintenanceWorker`
PeriodicTimer 60 giây; chạy ngay lúc startup; batch có thứ tự và scope riêng. Worker chỉ lấy ID ứng viên ngoài transaction, sau đó gọi service nghiệp vụ với SystemUser. Trong transaction đọc lại booking, PaidAmount, HoldExpiresAt và trạng thái; BR-22 hủy Online Pending quá hạn, tạo RefundRequest cho khoản thu một phần, audit cùng transaction. BR-23 đánh dấu NoShow nếu quá grace và chưa check-in. Cạnh tranh webhook/check-in phải khóa cùng booking; xử lý lặp không tạo thêm yêu cầu hoàn. Phát SignalR sau commit. Workers:Enabled chỉ một instance. Không dùng ExecuteUpdate tách rời audit.

### 10.2. SignalR – đồng bộ lịch
**Nguyên tắc**: kênh realtime chỉ là **tín hiệu "có thay đổi"**, không truyền dữ liệu cá nhân; client nhận tín hiệu rồi gọi lại `/api/schedule` (đã có kiểm soát quyền).
```csharp
[Authorize(Policy = Policies.Operations)]
public sealed class ScheduleHub(ICurrentUser user) : Hub
{
    public async Task JoinBranch(int branchId)
    {
        user.EnsureBranchAccess(branchId);                       // Admin: mọi chi nhánh; Manager/Staff: chi nhánh của mình
        await Groups.AddToGroupAsync(Context.ConnectionId, $"branch-{branchId}");
    }
}

public sealed class SignalRBookingNotifier(IHubContext<ScheduleHub> hub, ILogger<SignalRBookingNotifier> log) : IBookingNotifier
{
    public async Task ChangedAsync(int branchId, DateOnly day, int bookingId)
    {
        try { await hub.Clients.Group($"branch-{branchId}").SendAsync("bookingChanged", new { branchId, day, bookingId }); }
        catch (Exception ex) { log.LogWarning(ex, "Không gửi được realtime"); }          // không ảnh hưởng nghiệp vụ
    }
}
```
```js
// wwwroot/js/schedule-live.js
const conn = new signalR.HubConnectionBuilder().withUrl('/hubs/schedule').withAutomaticReconnect().build();
const refresh = debounce(() => grid.load(), 300);

conn.on('bookingChanged', e => { if (e.branchId === branchId && e.day === currentDay()) refresh(); });
conn.onreconnected(async () => { await conn.invoke('JoinBranch', branchId); stopPoll(); refresh(); });
conn.onclose(() => { banner('Đang ngoại tuyến – dữ liệu có thể cũ'); startPoll(); });   // dự phòng 15 giây
await conn.start(); await conn.invoke('JoinBranch', branchId);
```
Client `signalR` tự host trong `wwwroot/lib`; cookie phiên đi kèm kết nối WebSocket cùng nguồn; `connect-src` có `wss://{host}`. Khi người dùng bị khóa, kết nối đang mở chỉ nhận tín hiệu không chứa dữ liệu nhạy cảm và lần gọi `/api/schedule` kế tiếp bị bộ kiểm cookie từ chối. Scale-out cần Redis backplane (`AddStackExchangeRedis`) – ngoài v1.0 (A-13).

## 11. Thiết kế báo cáo

### 11.1. Định nghĩa chỉ số
Công thức dưới đây là mặc định theo A-10/D-04; mọi thay đổi phải cập nhật đồng thời `ReportService` và test đối soát SQL.

| Chỉ số | Định nghĩa | Ghi chú |
|---|---|---|
| Tổng doanh thu | `Σ(Deposit + Final) − Σ Refund` theo `PaymentTime` trong kỳ | Tiền thực thu; cọc bị mất (hủy < 24 giờ, NoShow) tự nằm trong doanh thu |
| Tổng lượt đặt | Số đơn `Completed` có `StartTime` trong kỳ | – |
| Tổng giờ chơi | `Σ (EndTime − StartTime)` của đơn `Completed` / 60 | – |
| Tỷ lệ lấp đầy | `Σ phút đã dùng (CheckedIn + Completed) / (số sân hoạt động × 1.080 phút × số ngày)` | 1.080 = 18 giờ × 60 |
| Top sân | Sắp theo tỷ lệ lấp đầy từng sân, lấy 10 | – |
| Top khách | Theo số lượt và theo tiền thực trả; loại hồ sơ "Khách lẻ" | – |

### 11.2. Truy vấn và chỉ mục
```sql
-- Doanh thu theo ngày (một chi nhánh hoặc toàn hệ thống)
SELECT CAST(p.PaymentTime AS date) AS [Day],
       SUM(CASE WHEN p.PaymentType = 'Refund' THEN -p.Amount ELSE p.Amount END) AS Revenue
FROM dbo.Payments p
JOIN dbo.Bookings b ON b.Id = p.BookingId
JOIN dbo.Courts   c ON c.Id = b.CourtId
WHERE p.PaymentTime >= @from AND p.PaymentTime < @toExclusive
  AND (@branchId IS NULL OR c.BranchId = @branchId)
GROUP BY CAST(p.PaymentTime AS date)
ORDER BY [Day];
```
Chỉ mục bổ sung: `IX_Payments_Time (PaymentTime) INCLUDE (BookingId, Amount, PaymentType)` và `IX_Bookings_Status_Start (Status, StartTime) INCLUDE (CourtId, CustomerId, EndTime, FinalAmount)`.

- Phép tổng hợp chạy **trong SQL** (LINQ `GroupBy` → `SUM`), chiếu thẳng sang DTO, không tải bản ghi về bộ nhớ.
- Với Manager, controller **bỏ qua** `branchId` của client và dùng `ICurrentUser.BranchId`; service kiểm lại (FR-RPT-07).
- Khoảng ngày ≤ 366; `toExclusive = ngày cuối + 1` để không bỏ sót giao dịch trong ngày cuối.
- Bộ đệm `IMemoryCache`: khóa gồm **(vai trò, chi nhánh hiệu lực, tham số)**; 60 giây nếu kỳ chứa hôm nay, 10 phút nếu kỳ đã khép. Tuyệt đối không dùng khóa chỉ theo tham số (rò dữ liệu giữa chi nhánh).

### 11.3. Hiển thị và xuất file
- `ReportsController` trả JSON gọn cho Chart.js (`{ labels, datasets }`); `reports.js` dựng biểu đồ bằng `canvas`, **kèm bảng dữ liệu** bật được cho trình đọc màn hình.
- Biểu đồ so sánh 3 chi nhánh chỉ dựng khi là Admin; endpoint có `[Authorize(Policy = Admin)]`.
- CSV: UTF-8 **có BOM**, phân cách `,`; chống **CSV injection** – ô bắt đầu bằng `=`, `+`, `-`, `@` thêm tiền tố `'`. Excel (`.xlsx` qua ClosedXML) là mức Could.

## 12. Hóa đơn và in ấn
**Dữ liệu** `InvoiceDto`: chi nhánh (tên, địa chỉ, hotline), mã đơn, ngày giờ chơi, sân, chi tiết block giá, `OriginalAmount`, chiết khấu, `FinalAmount`, các khoản đã thu (kèm phương thức và mã tham chiếu), còn lại, thu ngân, thời điểm in, nhãn **"Tạm tính"/"Đã thanh toán"**.

- `InvoicesController.Show(bookingId, format)` kiểm quyền bằng `ScopedTo`, dựng `InvoiceDto` bằng `IInvoiceService`, trả view `Invoice.cshtml` (không dùng layout quản trị).
- Hai CSS in riêng theo `format`: `print-a5.css` (`@page { size: A5; margin: 8mm; }`) và `print-80mm.css` (`@page { size: 80mm auto; margin: 3mm; }`); phần tử điều hướng gắn `.no-print`.
- Nút "In" gọi `window.print()` từ file JS tĩnh (không inline).
- Mỗi lần in ghi audit `Invoice.Print`; từ lần thứ hai trên cùng đơn hiển thị dấu **"BẢN IN LẠI"**.
- PDF (Could): QuestPDF (giấy phép Community) dựng từ cùng `InvoiceDto`.
- Lưu ý pháp lý: đây là **phiếu thanh toán nội bộ**, không thay hóa đơn điện tử theo quy định thuế (ví dụ Nghị định 123/2020/NĐ-CP). Nếu phải xuất hóa đơn điện tử thì tích hợp riêng – ngoài v1.0.

## 13. Ghi log, giám sát, kiểm tra sức khỏe
| Hạng mục | Thiết kế |
|---|---|
| Log có cấu trúc | Serilog → console (JSON) + file xoay vòng theo ngày (giữ 30 ngày); mức log cấu hình qua `appsettings` |
| Trường chuẩn | `CorrelationId`, `UserId`, `Role`, `BranchId`, `RequestPath`, `ElapsedMs` |
| `CorrelationId` | Middleware đọc/sinh `X-Correlation-ID`, trả lại trong response, đưa vào `ProblemDetails.traceId`, `AuditLogs.CorrelationId` và trang lỗi 500 |
| Được log | Request chậm (> 1 giây), lỗi 5xx, từ chối quyền, retry giao dịch/deadlock, mỗi lượt worker, lỗi SignalR, kết quả xử lý webhook (trạng thái, không kèm nội dung) |
| **Không** được log | Mật khẩu, token, cookie, khóa webhook, `PasswordHash`; SĐT/email/nội dung chuyển khoản được che bớt |
| Health | `/health/live`, `/health/ready` (kiểm DB) cho Docker/Nginx/giám sát ngoài |
| Chỉ số (tùy chọn) | OpenTelemetry: số đơn tạo/giờ, tỉ lệ `BKG_CONCURRENCY`, độ trễ API lịch, số retry giao dịch, độ trễ webhook→Confirmed |
| Cảnh báo đề xuất | `ready` lỗi > 2 phút; tỉ lệ 5xx > 1%; `BKG_CONCURRENCY` tăng đột biến; worker không có lượt thành công > 5 phút; giao dịch ngân hàng tồn đọng > 30 phút |

## 14. Cấu hình và triển khai

### 14.1. Cấu hình
```json
{
  "ConnectionStrings": { "Default": "" },
  "Security": { "BcryptWorkFactor": 12, "CookieIdleHours": 2, "CustomerRememberDays": 14 },
  "Workers": { "Enabled": true },
  "Payment": { "BankTransfer": { "Enabled": true, "Provider": "sepay", "WebhookApiKeys": [], "ReconcileMinutes": 5, "ProviderApiToken": "" } },
  "Smtp": { "Enabled": false, "Host": "", "Port": 587, "From": "" },
  "Serilog": { "MinimumLevel": { "Default": "Information", "Override": { "Microsoft": "Warning" } } },
  "ForwardedHeaders": { "KnownProxies": [ "127.0.0.1" ] }
}
```
Giá trị bí mật (chuỗi kết nối, khóa webhook, token API) lấy từ biến môi trường (`ConnectionStrings__Default`, `Payment__BankTransfer__WebhookApiKeys__0`…). Giá trị nghiệp vụ (tỷ lệ cọc, thời lượng…) nằm trong `SystemSettings` để Admin đổi không cần triển khai lại.

### 14.2. Container
```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/AeroZone.Web -c Release -o /app --no-self-contained

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080 TZ=Asia/Ho_Chi_Minh
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "AeroZone.Web.dll"]
```
```yaml
# docker-compose.yml (Staging/demo)
services:
  db:
    image: mcr.microsoft.com/mssql/server:2022-latest
    environment: { ACCEPT_EULA: "Y", MSSQL_SA_PASSWORD: "${SA_PASSWORD}" }
    volumes: [ "dbdata:/var/opt/mssql" ]
  web:
    build: .
    depends_on: [ db ]
    environment:
      ConnectionStrings__Default: "Server=db;Database=AeroZone;User Id=app;Password=${APP_DB_PASSWORD};TrustServerCertificate=True"
      ASPNETCORE_ENVIRONMENT: Staging
    ports: [ "8080:8080" ]
volumes: { dbdata: {} }
```
Phía trước cần Nginx (hoặc IIS ARR) làm TLS, HSTS, nén, `X-Forwarded-*`. Bắt buộc `TZ=Asia/Ho_Chi_Minh` và `IClock` tự quy đổi múi giờ để đúng cả trên Linux (R-05).

### 14.3. CI/CD (GitHub Actions – khung)
```yaml
name: ci
on: [pull_request, push]
jobs:
  build-test:
    runs-on: ubuntu-latest            # có sẵn Docker cho Testcontainers
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with: { dotnet-version: 8.0.x }
      - run: dotnet restore
      - run: dotnet build -c Release --no-restore -warnaserror
      - run: dotnet test -c Release --no-build --collect:"XPlat Code Coverage"
      - run: dotnet list package --vulnerable --include-transitive
      - run: dotnet publish src/AeroZone.Web -c Release -o out
```
Cổng chất lượng: test đỏ, độ phủ Application < 85%, hoặc gói có lỗ hổng High/Critical → **không merge** (NFR-MNT-04). Staging triển khai tự động từ `main`; Production cần duyệt thủ công.

### 14.4. Lệnh dòng lệnh (`--seed-only`, `--verify`)
Xử lý **trước khi** khởi động Kestrel để chạy như công cụ một lần:
```csharp
public static class CliRunner
{
    public static async Task<bool> TryRunAsync(string[] args, IServiceProvider sp)
    {
        var wantSeed   = args.Contains("--seed-only");
        var wantVerify = args.Contains("--verify");
        if (!wantSeed && !wantVerify) return false;

        await using var scope = sp.CreateAsyncScope();
        if (wantSeed)
        {
            var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().RunAsync(env);   // migrate + seed theo môi trường (5.6)
            Console.WriteLine("Seed hoàn tất.");
        }
        if (wantVerify)
        {
            var report = await scope.ServiceProvider.GetRequiredService<SystemVerifier>().RunAsync();
            report.Print();                                  // ĐẠT/KHÔNG ĐẠT từng tiêu chí
            Environment.ExitCode = report.AllPassed ? 0 : 1;
        }
        return true;                                         // đã xử lý: không chạy web server
    }
}
```
`--verify` kiểm tối thiểu: kết nối DB; migration đã áp dụng; số chi nhánh/sân/tài khoản seed đúng kỳ vọng; bảng giá phủ kín cả hai loại ngày (BR-10); hạng thẻ có `MinPoints = 0`; không có hai đơn chồng lấn; `PaidAmount` khớp tổng `Payments`; mỗi đơn `Completed` có đúng một bản ghi cộng điểm; không có tài khoản dùng mật khẩu mặc định ở Production; chi nhánh bật chuyển khoản có đủ thông tin tài khoản nhận. Mã thoát ≠ 0 khi thất bại để CI dừng.

### 14.5. Cơ sở dữ liệu: migration, sao lưu, phát hành
1. Phát hành dùng **migration bundle** (`dotnet ef migrations bundle`) chạy bằng tài khoản DDL; ứng dụng chạy bằng tài khoản quyền tối thiểu. Không gọi `Database.Migrate()` lúc khởi động ở Production.
2. Quy trình: sao lưu đầy đủ → thông báo bảo trì → chạy bundle → triển khai bản web mới → `--verify` → mở lại.
3. Migration **tương thích ngược một phiên bản** (thêm cột nullable/default trước, bỏ cột ở lần phát hành sau) để quay lui ứng dụng không cần quay lui DB.
4. Sao lưu: full hằng đêm, log 15 phút (NFR-REL-02); kiểm thử khôi phục mỗi quý; lưu bản sao ngoài máy chủ.
5. Quay lui: giữ ảnh container bản trước; nếu migration chỉ chứa thay đổi tương thích ngược thì chỉ cần triển khai lại bản cũ.

| Môi trường | Dữ liệu | Seed | Chứng chỉ | Log |
|---|---|---|---|---|
| Development | Cục bộ/container | Đầy đủ, mật khẩu `123456` | Chứng chỉ phát triển | Debug, console |
| Staging | SQL Server riêng | Đầy đủ (dữ liệu giả) | Hợp lệ | Information |
| Production | SQL Server riêng, sao lưu | Tối thiểu + Admin từ biến môi trường | Hợp lệ + HSTS | Information, giữ 30 ngày |

## 15. Chiến lược kiểm thử

### 15.1. Tháp kiểm thử
| Tầng | Công cụ | Phạm vi | Chạy ở |
|---|---|---|---|
| Đơn vị | xUnit, FluentAssertions, NSubstitute | Bộ luật thuần (`BookingRules`, `GapRule`, `PricingCalculator`, `CheckCoverage`, `BookingStateMachine`, hoàn cọc, `PayRef`, VietQR), validator; **bộ test nghiệp vụ (213 test cũ nếu có)** | Mỗi commit |
| Dịch vụ (InMemory) | EF Core InMemory | Logic truy vấn, báo cáo đối soát | Mỗi commit |
| Tích hợp DB thật | Testcontainers.MsSql | **Đồng thời, cô lập, retry, chỉ mục, migration, bất biến dữ liệu, đối soát ngân hàng** | Mỗi PR |
| Tích hợp web | `WebApplicationFactory` + cookie giả | Phân quyền, IDOR, CSRF, ánh xạ lỗi, header bảo mật, rate limit, webhook | Mỗi PR |
| Kiến trúc | NetArchTest | Quy tắc phụ thuộc, cấm `DateTime.Now`, `Html.Raw` | Mỗi commit |
| E2E | Playwright | Luồng chính trên Chrome + Firefox + viewport mobile (dùng nhà cung cấp thanh toán giả) | Hằng đêm/trước phát hành |
| Tải | k6 | NFR-PERF-01…03, 50 người dùng đồng thời | Trước phát hành |

### 15.2. Ánh xạ BR → test (tối thiểu)
| BR | Test dương | Test âm |
|---|---|---|
| BR-01 | 06:00–07:00, 23:00–24:00 | 05:30; kết thúc 24:30; phút :15 |
| BR-02 | 60 và 240 phút | 30 và 270 phút |
| BR-03 | Liền kề không trùng | Chồng 1 slot; đơn `Cancelled` không chặn |
| BR-04 | Bảng ví dụ 6.3 SRS (6 dòng) | Hai phía; sát giờ mở/đóng cửa |
| BR-05 | Walk-in 17:18 → 17:00 | Đặt trước giờ quá khứ |
| BR-06 | Một thắng trong 50/1.000 song song | Bất biến không chồng lấn |
| BR-07/08/09/11 | Ví dụ 6.3 (220.000 → 198.000 → cọc 60.000); cuối tuần | Khung giá thiếu → `PRC_NOT_COVERED` |
| BR-10 | Bộ phủ kín | Hở, chồng, thiếu 06:00, thiếu 24:00 |
| BR-12/13 | Cọc đủ → Confirmed; thu đủ → Completed | Cọc thiếu; thu vượt; trạng thái sai |
| BR-14 | Hủy cách 24 giờ đúng (≥) hoàn đủ | 23 giờ 59 phút không hoàn |
| BR-15/16 | 480+25 → Bạc; đúng ngưỡng | Hoàn tất lặp không cộng thêm |
| BR-17 | Điều chỉnh giảm → điểm âm tương ứng | Hủy/NoShow không phát sinh điểm; `TotalPoints` không âm |
| BR-18/19 | Sinh 4 tuần; hủy giữ đơn quá khứ | 1 tuần xung đột; cả 4 xung đột; chạy lại không trùng |
| BR-20/21 | – | SĐT trùng (kể cả xóa mềm); `DELETE` bị chặn |
| BR-22/23 | Đơn quá hạn bị hủy; đơn vắng mặt thành NoShow | Cọc một phần hết hạn bị hủy và tạo yêu cầu hoàn; ân hạn PayRef; worker chạy hai lần không đổi kết quả |
| BR-24 | 7 tình huống ở bảng 6.4 SRS | Gửi lại 20 lần → một khoản thu |

### 15.3. Kiểm thử bảo mật bắt buộc
- Ma trận quyền 19 dòng × 4 vai trò; mọi endpoint có chính sách tường minh (8.4).
- IDOR: khách A/B ở mọi route (kể cả `qr.png`, `payment-status`); Manager chi nhánh 1 → dữ liệu chi nhánh 2 (kể cả đối soát chuyển khoản).
- CSRF: POST thiếu/sai token → 400.
- Đăng nhập: khóa sau 5 lần; thông điệp không lộ tài khoản; thời gian phản hồi tài khoản có/không tồn tại chênh lệch trong ngưỡng.
- XSS: tên khách và nội dung chuyển khoản chứa `<script>…` hiển thị dạng văn bản ở lưới, danh sách, hóa đơn, báo cáo, màn hình đối soát.
- Open redirect; cờ cookie; vô hiệu phiên; header CSP/HSTS/nosniff; không lộ `Server`/`X-Powered-By`; rate limit → 429; CSV injection.
- Webhook: sai/thiếu khóa → 401; quá 64 KB → 413; endpoint mô phỏng không tồn tại ngoài Development.
- Quét phụ thuộc (`dotnet list package --vulnerable`) và quét ảnh container ở CI.

## 16. Kế hoạch triển khai
ROADMAP.md tại root là kế hoạch theo ngày duy nhất. Ước lượng gốc 51–59 người-ngày (+/-30%); 30 ngày là mục tiêu RC tích cực, không phải cam kết. Mỗi ngày có PR, test và acceptance gate; nếu không đạt thì chuyển ngày, không bỏ test. Mỗi sprint kết thúc bản chạy được, staging từ khi có luồng đầu cuối.

## 17. Truy vết và danh sách kiểm trước phát hành

### 17.1. NFR → thiết kế
| NFR | Đáp ứng bởi |
|---|---|
| NFR-PERF-01…06 | DTO chiếu thẳng, chỉ mục (5.1, 11.2), cache 60 giây, truy vấn gộp, `QueryCountTests` |
| NFR-REL-01…05 | Mục 9, 10.1, 14.5 |
| NFR-SEC-01…14 | Mục 8, 7.7, 13 |
| NFR-PAY-01…06 | Mục 18 |
| NFR-USA/COM/LOC | Mục 7.3, 7.4, 7.7; `RequestLocalization`; `.resx` |
| NFR-MNT-01…06 | Mục 3.3, 14.3, 15, 13 |

### 17.2. Danh sách kiểm trước khi phát hành
- [ ] test nghiệp vụ (213 test cũ nếu có) + test mới xanh; độ phủ Application ≥ 85%.
- [ ] `ConcurrencyTests` đạt trên SQL Server thật; truy vấn bất biến trả 0 dòng.
- [ ] Ma trận quyền và IDOR xanh; mọi endpoint có chính sách tường minh.
- [ ] Không còn tài khoản mật khẩu mặc định ở Production; `SEED_ADMIN_PASSWORD` đã dùng và đã bắt đổi.
- [ ] HTTPS + HSTS hoạt động; cookie `__Host-` đủ cờ; CSP không còn `unsafe-inline`.
- [ ] Tài khoản SQL ứng dụng không có DDL, không có `DELETE` trên bảng tài chính.
- [ ] Đã kiểm tra khôi phục từ bản sao lưu ít nhất một lần.
- [ ] `/health/ready` được giám sát; có cảnh báo.
- [ ] Đã quét mã QR bằng ≥ 3 app ngân hàng; đã chuyển thật số tiền nhỏ và đơn tự `Confirmed`; khóa webhook ngoài mã nguồn và đã thử xoay khóa.
- [ ] In thử hóa đơn A5 và 80 mm trên máy in thật của quầy.
- [ ] Đã chốt D-01…D-10 hoặc ghi rõ quyết định tạm.
- [ ] 22 kịch bản UAT đạt và được khách hàng/giảng viên xác nhận.

## 18. Thanh toán chuyển khoản tự động (FR-BNK-01…18, BR-24)

### 18.1. Quyết định thiết kế (ADR-16)
**Mô hình**: *mã VietQR theo đơn + thông báo biến động số dư (webhook)*. Tiền đi thẳng vào tài khoản ngân hàng của chủ sân; AeroZone chỉ **nhận thông báo** rồi đối chiếu bằng mã thanh toán `PayRef` trong nội dung chuyển khoản.

| Phương án | Ưu | Nhược | Kết luận |
|---|---|---|---|
| **A. Thông báo biến động số dư (SePay, Casso, …)** | Tiền vào thẳng tài khoản chủ sân, không cần cổng thẻ, tích hợp đơn giản (một webhook), khách dùng app ngân hàng quen thuộc | Phụ thuộc nhà cung cấp thông báo; khách có thể nhập sai nội dung; phải liên kết tài khoản ngân hàng với nhà cung cấp | **Chọn cho v1.0** |
| B. Cổng tạo link thanh toán có ký (payOS, …) | Khách thanh toán trên trang chuẩn, nhà cung cấp tự đối chiếu nội dung | Chuyển hướng ra ngoài, thêm vòng đời đơn thanh toán | Là adapter thay thế cùng interface |
| C. Cổng thẻ/ví (VNPay, MoMo, ZaloPay) | Nhiều phương thức | Đăng ký doanh nghiệp, hoàn tiền/đối soát phức tạp, chuyển hướng + IPN | Ngoài v1.0 |

**Adapter đầu tiên tham chiếu SePay.** Các trường dưới đây dựa trên tài liệu công khai của nhà cung cấp **tại thời điểm viết (11/2026)**: yêu cầu `POST` JSON có `id`, `gateway`, `transactionDate`, `accountNumber`, `code`, `content`, `transferType` (`in`/`out`), `transferAmount`, `referenceCode`; xác thực bằng header `Authorization: Apikey <khóa>`; phản hồi `2xx` được coi là thành công, ngược lại sẽ được gửi lại; nhà cung cấp **khuyến nghị tự chống trùng** theo `id`; có môi trường thử và cơ chế đối soát định kỳ. **Khi tích hợp thật phải đối chiếu lại tài liệu hiện hành và chạy thử trên môi trường thử**; tên trường có thể đổi. Phần còn lại của thiết kế **không phụ thuộc** nhà cung cấp cụ thể.

### 18.2. Luồng tuần tự
```
Khách        Trình duyệt        AeroZone Web          DB           Nhà cung cấp        Ngân hàng
  │ chọn CK ──▶│ POST /portal/bookings (method=Bank)                                      │
  │            │──────────────▶│ tạo đơn Pending + PayRef (giao dịch Serializable 9.3)    │
  │◀── trang thanh toán: QR (/qr.png), số tiền, PayRef, đếm ngược ──────│                │
  │ quét QR, chuyển tiền ─────────────────────────────────────────────────────────────▶│
  │            │               │                 │      ◀── thông báo biến động ───────│
  │            │               │◀── POST /webhooks/bank/sepay (Apikey) ─│               │
  │            │               │ 1 xác thực  2 LƯU BankTransactions  3 chống trùng      │
  │            │               │ 4 khớp PayRef, khóa đơn (UPDLOCK)  5 Payment + Confirmed│
  │            │               │ 6 commit  7 phát tín hiệu realtime  8 trả 200          │
  │            │ GET /portal/bookings/{id}/payment-status (3–5 giây/lần)                 │
  │◀── "Đã nhận cọc – đơn đã xác nhận" ─────│                                             │
```

### 18.3. Dữ liệu
```sql
CREATE TABLE dbo.BankTransactions (
    Id              bigint IDENTITY PRIMARY KEY,
    Provider        varchar(20)    NOT NULL,
    ProviderTxnId   varchar(64)    NOT NULL,
    ReferenceCode   varchar(100)   NULL,           -- mã tham chiếu của ngân hàng
    AccountNumber   varchar(30)    NOT NULL,
    Amount          decimal(18,0)  NOT NULL,
    Content         nvarchar(500)  NULL,
    TransactionTime datetime2(0)   NOT NULL,
    ReceivedAt      datetime2(0)   NOT NULL,
    ProcessedAt     datetime2(0)   NULL,
    Status          varchar(20)    NOT NULL,       -- Received, Matched, Partial, Excess, NeedsReview, LateOrInvalid, Unmatched, Ignored, Resolved
    BranchId        int            NULL,
    BookingId       int            NULL,
    PaymentId       int            NULL,
    ResolvedByUserId int           NULL,
    ResolutionNote  nvarchar(200)  NULL,
    RawJson         nvarchar(max)  NULL,           -- chỉ Admin xem; không log ra file
    CONSTRAINT UQ_BankTxn UNIQUE (Provider, ProviderTxnId)
);
CREATE INDEX IX_BankTxn_Status  ON dbo.BankTransactions(Status, ReceivedAt);
CREATE INDEX IX_BankTxn_Booking ON dbo.BankTransactions(BookingId);
```
`Branches.Bank*` do Admin cấu hình (UC-35, FR-BNK-14) và ghi audit; `Bookings.PayRef` sinh **khi tạo đơn** chọn chuyển khoản (đơn tại quầy để `NULL`).

### 18.4. Mã thanh toán `PayRef`
AZ + 8 ký tự từ alphabet `0123456789ABCDEFGHJKMNPQRSTVWXYZ` (32 ký tự). CSPRNG chọn từng ký tự đồng đều; unique index và retry va chạm; mã không chứa PII. Extract không phân biệt hoa thường, chỉ bỏ khoảng trắng/dấu gạch trong ứng viên; yêu cầu biên mã rõ và đúng độ dài, nhiều mã khác nhau => Unmatched. Test ký tự dễ nhầm, nhiều mã, mã dài hơn, mã sai và collision. Không dùng mã như thông tin xác thực.

### 18.5. Dựng mã VietQR và endpoint ảnh
Mã QR **sinh tại server** (không gọi dịch vụ ngoài, CSP `img-src 'self'` giữ nguyên). Chuỗi QR theo chuẩn EMVCo/VietQR (thẻ `00` phiên bản, `01` = `12` QR động, `38` thông tin tài khoản thụ hưởng qua NAPAS 247, `53` = `704`, `54` số tiền, `58` = `VN`, `62/08` nội dung, `63` CRC16-CCITT):
```csharp
public static string BuildVietQr(string bankBin, string account, long amount, string content)
{
    static string Tlv(string id, string v) => id + v.Length.ToString("00") + v;

    var beneficiary = Tlv("00", bankBin) + Tlv("01", account);
    var merchant = Tlv("38", Tlv("00", "A000000727") + Tlv("01", beneficiary) + Tlv("02", "QRIBFTTA"));
    var payload = Tlv("00", "01") + Tlv("01", "12") + merchant
                + Tlv("53", "704") + Tlv("54", amount.ToString())
                + Tlv("58", "VN") + Tlv("62", Tlv("08", content)) + "6304";
    return payload + Crc16(payload).ToString("X4");
}

static ushort Crc16(string s)
{
    ushort crc = 0xFFFF;
    foreach (var b in Encoding.ASCII.GetBytes(s))
    {
        crc ^= (ushort)(b << 8);
        for (var i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
    }
    return crc;
}
```
`GET /portal/bookings/{id}/qr.png` (chính sách `Customer`, `ScopedTo` nên chỉ chủ đơn xem được; `Cache-Control: no-store`) dựng PNG bằng thư viện `QRCoder` (MIT) từ chuỗi trên với `content = PayRef` (không dấu, ≤ 23 ký tự); số tiền = `DepositAmount` còn thiếu. **Bắt buộc quét thử bằng nhiều app ngân hàng thật** trước khi phát hành; nếu một ngân hàng không chấp nhận cấu trúc, phương án dự phòng là dùng dịch vụ tạo ảnh QR của nhà cung cấp (khi đó thêm tên miền đó vào `img-src` của CSP).

### 18.6. Giao diện nhà cung cấp và endpoint webhook
```csharp
public interface IBankTransferProvider
{
    string Name { get; }                                                        // "sepay", "casso", "payos" …
    bool Authenticate(HttpRequest request);                                     // khóa API hoặc chữ ký
    Task<IReadOnlyList<IncomingTransfer>> ParseAsync(Stream body, CancellationToken ct);
    Task<IReadOnlyList<IncomingTransfer>> FetchRecentAsync(DateTime from, CancellationToken ct);   // đối soát; có thể không hỗ trợ
}

public sealed record IncomingTransfer(string Provider, string ProviderTxnId, string? ReferenceCode, string AccountNumber,
    decimal Amount, bool IsIncoming, string? Content, string? Code, DateTime Time, string RawJson);
```
```csharp
[ApiController, AllowAnonymous, IgnoreAntiforgeryToken, EnableRateLimiting("webhook")]
[Route("webhooks/bank/{provider}"), RequestSizeLimit(65_536)]
public sealed class BankWebhookController(IEnumerable<IBankTransferProvider> providers,
        IBankReconciliationService recon, ILogger<BankWebhookController> log) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive(string provider, CancellationToken ct)
    {
        var p = providers.FirstOrDefault(x => x.Name.Equals(provider, StringComparison.OrdinalIgnoreCase));
        if (p is null || !p.Authenticate(Request)) return Unauthorized(new { success = false });

        IReadOnlyList<IncomingTransfer> items;
        try { items = await p.ParseAsync(Request.Body, ct); }
        catch (Exception ex) when (ex is JsonException or FormatException) { return BadRequest(new { success = false }); }

        foreach (var t in items)
        {
            try { await recon.ProcessAsync(t, ct); }
            catch (Exception ex)
            {
                log.LogError(ex, "Webhook {Provider} giao dịch {Txn} lỗi tạm thời", p.Name, t.ProviderTxnId);
                return StatusCode(503, new { success = false });                 // để nhà cung cấp gửi lại
            }
        }
        return Ok(new { success = true });                                        // kể cả Unmatched/Duplicate: gửi lại cũng vô ích
    }
}
```
Xác thực khóa API (adapter SePay), so sánh thời gian hằng định, cho phép hai khóa khi xoay khóa:
```csharp
public bool Authenticate(HttpRequest r)
{
    var h = r.Headers.Authorization.ToString();
    const string scheme = "Apikey ";
    if (!h.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return false;
    var presented = Encoding.UTF8.GetBytes(h[scheme.Length..].Trim());
    return _options.WebhookApiKeys.Any(k => CryptographicOperations.FixedTimeEquals(presented, Encoding.UTF8.GetBytes(k)));
}
```
Pipeline: endpoint này bỏ qua `FallbackPolicy` (`AllowAnonymous`), bỏ CSRF (không có cookie), có nhóm giới hạn tần suất riêng, và **không** chuyển hướng HTTP → HTTPS (nhà cung cấp phải gọi thẳng HTTPS).

### 18.7. `BankReconciliationService.ProcessAsync`
1. Xác thực rồi ghi BankTransactions Received độc lập, unique Provider/ProviderTxnId; duplicate không ghi lại, payload lệch phải cảnh báo.
2. Kiểm incoming, số tài khoản, PayRef duy nhất; sai/không khớp đưa hàng đợi. Lưu BookingId khi nhận diện được.
3. Trong transaction nghiệp vụ khóa booking và bank transaction theo thứ tự mục 9.3, đọc lại trạng thái cả hai. Chỉ Received được tự xử lý. Kiểm TransactionTime <= DepositDeadlineAt và now < HoldExpiresAt; đơn đã hủy không hồi sinh.
4. Pending hợp lệ: credit=min(amount, FinalAmount-PaidAmount); chỉ tạo Payment nếu credit>0, unique BankTransactionId và IdempotencyKey; cập nhật AppliedAmount; đủ cọc Confirmed, phần thừa Excess, thiếu Partial. Confirmed/CheckedIn NeedsReview; trạng thái cuối LateOrInvalid.
5. Lưu trạng thái, Payment, audit cùng transaction; notify sau commit. Quét Received chưa xử lý khi restart.
6. Manager/Admin chỉ được gán giao dịch chưa hạch toán vào Pending cùng chi nhánh và còn hợp lệ; không ghi lại AppliedAmount. Excess chỉ xử lý phần chưa hạch toán. RefundRequest cho khoản đã ghi booking tạo Refund Payment sau thực trả; tiền thừa/tiền muộn chưa hạch toán chỉ cập nhật RefundedAmount và audit, không giảm doanh thu booking.

### 18.8. Trang thanh toán của khách và cập nhật tức thời
- `GET /portal/bookings/{id}/payment-status` (chính sách `Customer`, `ScopedTo`) trả `{ status, paid, deposit, remaining, deadline }` – dữ liệu nhỏ, không có thông tin cá nhân.
- `payment-poll.js`: gọi mỗi 3 giây trong 2 phút đầu, sau đó 10 giây; **dừng** khi `status` là `Confirmed`/`Cancelled` hoặc quá hạn; tạm dừng khi tab ẩn (`visibilityState`); thành công thì đổi giao diện sang "Đã nhận cọc" và vô hiệu mã QR.
- Hiển thị `remaining` khi chuyển thiếu (FR-BNK-07). Nếu sau 5 phút kể từ lúc khách bấm "Tôi đã chuyển khoản" (nút chỉ mở hướng dẫn, **không** đổi trạng thái đơn) mà chưa thấy cập nhật, trang hiện hướng dẫn liên hệ hotline chi nhánh kèm mã đơn.
- Phía lễ tân: `IBookingNotifier` phát `bookingChanged`, lưới tải lại (10.2) và khối đơn đổi màu `Confirmed`.

### 18.9. Tác vụ nền bổ sung
Quét Received theo batch mỗi phút, gọi ProcessAsync idempotent; đối soát API định kỳ nếu provider hỗ trợ. Worker hết hạn sử dụng HoldExpiresAt và transaction chung mục 10.1; webhook muộn vào hàng đợi hoàn, không hồi sinh booking. Không giữ sân vô hạn vì giao dịch Received.

### 18.10. Màn hình đối soát và phân quyền
| Route | Chính sách | Phạm vi |
|---|---|---|
| `GET /manage/bank-transactions` | `ManagerUp` | Admin: tất cả; Manager: chỉ `BranchId` của mình (lọc ở server) |
| `POST /manage/bank-transactions/{id}/assign` | `ManagerUp` | Kiểm tra đơn thuộc chi nhánh người thao tác; bắt buộc `reason` |
| `POST /manage/bank-transactions/{id}/ignore`, `/refunded` | `ManagerUp` | Như trên |
| `GET /manage/bank-transactions/{id}/raw` | `Admin` | Xem `RawJson` đã mã hóa HTML |
| `GET/POST /manage/branches/{id}/bank` | `Admin` | Cấu hình tài khoản nhận; ghi audit giá trị cũ/mới |

### 18.11. Mô hình đe dọa riêng cho thanh toán
| Mối đe dọa | Biện pháp |
|---|---|
| Giả mạo thông báo "đã nhận tiền" (lộ/đoán khóa) | Khóa ≥ 32 byte ngẫu nhiên, so sánh hằng định, xoay khóa, giới hạn IP nếu nhà cung cấp công bố dải IP, cảnh báo giao dịch bất thường, **đối chiếu sao kê ngân hàng hằng ngày** (kiểm soát cuối cùng ngoài hệ thống). Với giao dịch giá trị lớn có thể bật thêm bước gọi API nhà cung cấp để xác minh |
| Gửi lại/phát lại thông báo thật | Chống trùng theo mã giao dịch + `IdempotencyKey` |
| Khách tự khai "đã chuyển" | Không có thao tác nào của khách làm đổi trạng thái thanh toán; chỉ thông báo đã xác thực mới ghi `Payment` |
| Truy cập QR/trạng thái của đơn người khác (IDOR) | `ScopedTo`; trả 404 |
| Nội dung chuyển khoản độc hại (`<script>`, chuỗi SQL) | Mã hóa HTML khi hiển thị, `textContent` trong JS, truy vấn tham số hóa (`FromSqlInterpolated`), cắt độ dài 500 ký tự |
| Tấn công từ chối dịch vụ lên webhook | Giới hạn 64 KB, giới hạn tần suất riêng, xử lý nhanh |
| Lộ `RawJson` (số tài khoản, nội dung) | Chỉ Admin xem, không ghi vào log file, che bớt trong log |
| Tiền về nhầm đơn do khách sửa nội dung | Chỉ khớp theo PayRef đầy đủ; còn lại vào `Unmatched` cho người duyệt |

### 18.12. Cấu hình và vận hành
Các bước đưa vào vận hành:
1. Đăng ký nhà cung cấp, **liên kết tài khoản ngân hàng** của từng chi nhánh theo hướng dẫn của họ; kiểm tra phí/điều khoản (D-01).
2. Khai báo webhook: URL `https://<tên-miền>/webhooks/bank/sepay`, kiểu xác thực khóa API, bật gửi lại khi lỗi; có thể lọc chỉ gửi giao dịch tiền vào có mã thanh toán.
3. Đặt khóa bằng biến môi trường (không commit): `Payment__BankTransfer__WebhookApiKeys__0` (thêm `__1` khi xoay khóa).
4. Admin nhập tài khoản nhận cho từng chi nhánh (UC-35).
5. Chạy thử trên **môi trường thử** của nhà cung cấp, rồi chuyển **số tiền nhỏ thật** (ví dụ 10.000 ₫) và xác nhận đơn tự `Confirmed`.
6. Bật `Enabled` cho khách; theo dõi hàng đợi đối soát trong tuần đầu; đối chiếu sao kê hằng ngày.

Phát triển cục bộ (máy chủ không có địa chỉ công khai): dùng đường hầm HTTPS tới cổng cục bộ, hoặc endpoint **mô phỏng chỉ có ở Development** `POST /dev/bank/simulate { payRef, amount }` tạo một `IncomingTransfer` giả đi qua đúng `ProcessAsync` (không có ở Staging/Production; kiểm bằng test cấu hình).

### 18.13. Kiểm thử
| Loại | Nội dung |
|---|---|
| Đơn vị | `PayRef.Generate/Extract` (chèn khoảng trắng, dấu gạch, chữ thường, nhiều mã trong nội dung); `BuildVietQr` + CRC so với vectơ kiểm chứng; bảng quyết định BR-24 (7 tình huống) |
| Tích hợp (SQL Server thật) | Cùng giao dịch gửi 20 lần song song → đúng một `Payment`; hai giao dịch khác nhau cùng PayRef đồng thời → `PaidAmount` đúng; giao dịch `Received` xử lý dở rồi gửi lại → được xử lý; chuyển thiếu rồi bù; chuyển thừa không vượt `FinalAmount` |
| Web | Sai/thiếu khóa → 401; quá 64 KB → 413; webhook không bị CSRF/rate limit mặc định chặn; endpoint mô phỏng không tồn tại ngoài Development; IDOR trên `qr.png`, `payment-status` |
| Worker | BR-22 có ân hạn; không hủy đơn đã nhận tiền một phần; quét giao dịch dở; đối soát chạy hai lần không đổi kết quả |
| E2E | UAT-15…21 (SRS 12.1) bằng Playwright với nhà cung cấp giả |
| Thủ công trước phát hành | Quét QR bằng ≥ 3 app ngân hàng; chuyển tiền thật số nhỏ; kiểm tra sao kê khớp hàng đợi đối soát |

## 19. Thiết kế bổ sung v2.1
Áp dụng sau khi DECISIONS.md được duyệt. DATABASE_DESIGN.md là schema vật lý mục tiêu; các đoạn DDL/code mục 5/6/18 cũ chỉ minh họa, không chạy nguyên văn.
- BookingPriceDetails lưu snapshot, RefundRequests tách nghĩa vụ và dòng tiền, BookingCodeSequences cấp số theo ngày; Customer/BankTransaction/RefundRequest RowVersion; Booking Notes, DepositDeadlineAt, HoldExpiresAt, CheckedInAt, CompletedAt.
- Create/Reschedule phải đọc lại dữ liệu trong transaction, giới hạn Pending online theo khóa khách, request key theo actor+operation+payload; validate trước khi trả kết quả idempotent. Tạo FixedSchedule dùng khóa yêu cầu unique; tất cả đường ghi lịch dùng cùng giao thức khóa.
- PaymentService có CompleteAsync cho CheckedIn đã đủ tiền; zero deposit chuyển Confirmed không Payment. RefundService chỉ ghi ledger khi thực trả; đối soát tiền thừa ngoài ledger. LoyaltyService điều chỉnh điểm ròng và khóa Customer; không tích điểm khách lẻ.
- PriceRule mốc bội 30, giá không âm, snapshot lưu cùng booking. Không tin giá client; cache chỉ cho preview, tạo đơn đọc dữ liệu nhất quán.
- SignalR chỉ invalidate sau commit; revision lịch phải bao gồm hủy và thay đổi sân/chi nhánh, hoặc bỏ ETag v1.0.
- PayRef AZ + 8 ký tự (tổng 10); CSPRNG, unique retry, regex chỉ nhận đúng một mã khác biệt. Dùng tài khoản nhận duy nhất theo chi nhánh. QR còn thiếu cọc, không sinh QR khi đã đủ.
- Health endpoints khai báo AllowAnonymous có chủ đích, không trả chi tiết bí mật. Webhook không redirect HTTP sang HTTPS để nhận payload; proxy chỉ cho HTTPS. RateLimiter theo user sau Authentication.
- Production migration riêng bằng bundle; không chạy demo seed, không dùng runtime .NET 8 hết hỗ trợ. SQL Express backup qua scheduler ngoài, kiểm thử restore.
