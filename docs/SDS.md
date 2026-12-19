# SDS — Đặc tả thiết kế hệ thống Quản lý Sân Cầu Lông (Web ASP.NET Core 8)

*Software Design Specification · v2.3 · Đi kèm tài liệu SRS · Môn PRN212 · Kế hoạch triển khai hệ thống web*

> Baseline v2.3 gồm D-01–D-22 và D-17a/D-17b đã được chủ dự án duyệt ngày 30/11/2026. Nguồn tại DECISIONS.md. AZ-003 v2.2.1 đã nghiệm thu tại `499a1bc`. AZ-003.5 cập nhật đặc tả và mapping offline. .NET 8 chỉ dùng PRN212/demo cô lập.

## 1. Giới thiệu

### 1.1. Mục đích và phạm vi
Tài liệu mô tả **cách** hiện thực các yêu cầu trong SRS: kiến trúc, lược đồ dữ liệu, thiết kế từng tầng, bảo mật, đồng thời, thanh toán chuyển khoản tự động, triển khai, kiểm thử và kế hoạch sprint. Mã yêu cầu (`FR-*`, `NFR-*`, `BR-*`, `UC-*`, `A-*`, `D-*`) tham chiếu trực tiếp SRS.

**Lưu ý về mã mẫu**: các đoạn code là *khung minh họa có thể biên dịch về ý tưởng*, chưa được chạy trên dự án thật; chữ ký phương thức là đề xuất. Khi hiện thực, đối chiếu với mã nguồn nghiệp vụ hiện có của dự án.

### 1.2. Nguyên tắc thiết kế (xếp theo ưu tiên)
1. **Đúng đắn trước tiên** – không đặt trùng sân, không sai tiền, không để dữ liệu nửa vời (NFR-REL-03/04).
2. **Tái sử dụng nghiệp vụ đã kiểm chứng** – tầng Service và bộ test nghiệp vụ (test theo RTM) được giữ làm lưới an toàn (C-02).
3. **An toàn mặc định** – từ chối theo mặc định; quyền kiểm ở server và ở service (NFR-SEC-01).
4. **Đơn giản đủ dùng** – MVC + JavaScript thuần cho đúng chỗ cần tương tác, không dùng SPA nặng cho nhóm nhỏ.
5. **Kiểm thử được** – mọi phụ thuộc ngoại cảnh (thời gian, người dùng hiện tại, DB, nhà cung cấp thanh toán) đi qua interface.
6. **Vận hành được** – log có cấu trúc, health check, cấu hình theo môi trường, triển khai bằng container.

## 2. Quyết định kiến trúc (ADR)
| ID | Quyết định | Phương án đã cân nhắc | Lý do chọn | Hệ quả/đánh đổi |
|---|---|---|---|---|
| ADR-01 | **ASP.NET Core 8 MVC (Razor Views) + JSON endpoint cho lưới lịch** | Blazor Server; Razor Pages; Web API + React/Vue | Render phía server nhanh, dễ bảo mật, hợp với tầng Service sẵn có; Blazor Server giữ trạng thái theo kết nối (khó scale, mất phiên khi rớt mạng); SPA tăng gấp đôi khối lượng việc | Tự viết JS cho lưới lịch và xem trước giá |
| ADR-02 | **4 project**: Domain, Application, Infrastructure, Web (+ Tests) | 1 project; 3 project | Tách sạch giao diện khỏi nghiệp vụ; kiểm được bằng test kiến trúc | Thêm thời gian dựng nền ở Sprint 0 |
| ADR-03 | **Cookie authentication trên `Users`, BCrypt và Google OIDC cho Customer** | ASP.NET Core Identity; JWT | Giữ lược đồ người dùng riêng; vô hiệu phiên ngay khi khóa tài khoản; JWT không cần cho ứng dụng render phía server | Phân giải đa định danh, khóa tạm và reset qua OTP theo mục 8 |
| ADR-04 | **`AddDbContextFactory` + `AppDbContext` phạm vi request** | Chỉ `AddDbContext` | Service tạo context ngắn hạn cho từng thao tác; worker nền dùng được factory | Mỗi phương thức service là một đơn vị công việc |
| ADR-05 | **SignalR** đồng bộ lịch realtime | Polling; Server-Sent Events | Tích hợp sẵn, tự dự phòng long polling, có nhóm kết nối | Scale-out cần Redis backplane (A-13) |
| ADR-06 | **Bootstrap 5.3 + Bootstrap Icons + Chart.js 4 + ES modules thuần, tự host** | Tailwind; MudBlazor; React | Nhẹ, học nhanh, không cần bundler, CSP chặt | Giao diện tối giản |
| ADR-07 | **Hóa đơn = trang HTML + CSS `@media print`** (PDF tùy chọn qua QuestPDF) | PDF bắt buộc | In trực tiếp từ trình duyệt, không cần driver | Khung in phụ thuộc trình duyệt → cần hướng dẫn cấu hình máy in |
| ADR-08 | **`BackgroundService`** cho tác vụ nền | Hangfire; Quartz | Ít phụ thuộc, nghiệp vụ đơn giản (quét mỗi phút) | Không có dashboard; phải tự đảm bảo idempotent |
| ADR-09 | Serializable + khóa transaction sp_getapplock, index + retry | Chỉ khóa phạm vi; process lock | Thống nhất khóa mọi đường ghi, chống trùng và race tài chính | Đo contention trên SQL thật; DATABASE_DESIGN §5 |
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
   ├─ AeroZone.UnitTests/         (test nghiệp vụ (test theo RTM) + test mới)
   ├─ AeroZone.IntegrationTests/  (WebApplicationFactory + Testcontainers SQL Server)
   └─ AeroZone.E2E/               (Playwright)
```

### 3.3. Quy tắc phụ thuộc (kiểm bằng test kiến trúc)
| Từ \ Đến | Domain | Application | Infrastructure | Web | EF Core / ASP.NET |
|---|:-:|:-:|:-:|:-:|:-:|
| **Domain** | – | ✖ | ✖ | ✖ | ✖ |
| **Application** | ✔ | – | ✖ | ✖ | ✖ |
| **Infrastructure** | ✔ | ✔ | – | ✖ | EF Core ✔, chỉ ngoại lệ lưu khóa EF Data Protection theo D-17a |
| **Web** | ✔ | ✔ | ✔ (chỉ để đăng ký DI) | – | ✔ |

`ArchitectureTests` (NetArchTest) chỉ cho phép package EF Data Protection chính thức và phụ thuộc cần thiết để lưu khóa tại Infrastructure. Vẫn chặn MVC, HttpContext, authentication handlers, authorization middleware và các triển khai Web khác. Các kiểm tra bắt buộc: Domain/Application không tham chiếu `Microsoft.EntityFrameworkCore`, `Microsoft.AspNetCore.*`; controller không dùng `AppDbContext` trực tiếp; không đâu gọi `DateTime.Now/UtcNow`; không `Html.Raw` với dữ liệu người dùng (quét mã).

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
// Milestone sau AZ-003: cấu hình lưu khóa DB và mã hóa khóa at rest theo D-17a.
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("db", tags: new[] { "ready" });
builder.Services.AddHostedService<BookingMaintenanceWorker>();

var app = builder.Build();
if (await CliRunner.TryRunAsync(args, app.Services)) return;          // --seed-only, --verify

app.UseForwardedHeaders();
app.UseExceptionHandler("/error/500");
app.UseHsts();
// HTTPS redirect only browser routes; reject HTTP webhook at proxy/app.
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/webhooks/bank"), b => b.UseHttpsRedirection()); // reject HTTP webhook explicitly at ingress and handler
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStaticFiles();
app.UseSerilogRequestLogging();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.MapHub<ScheduleHub>("/hubs/schedule");
app.MapHealthChecks("/health/live", new() { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new() { Predicate = r => r.Tags.Contains("ready") }).AllowAnonymous();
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

### 4.2. Foundation
AZ-002 đã tạo 4 project sản phẩm + 3 test, SDK 8.0.424, local dotnet-ef 8.0.30, Result<T>, IClock, ICurrentUser, DI và smoke/architecture tests theo báo cáo commit 1913568. Không viết lại nền tảng. AZ-003 đã giao mapping v2.2.1. AZ-003.5 cập nhật v2.3 offline, AZ-004 migration/seed, AZ-005 CI/Testcontainers và fake Email/SMS. Domain/Application không EF/ASP.NET. Kiểm tra code thực tế trước khi dùng chữ ký ví dụ.

## 5. Thiết kế dữ liệu
### 5.1. Danh mục bảng
[DATABASE_DESIGN.md](DATABASE_DESIGN.md) §1–4 là hợp đồng vật lý duy nhất: Branches, Courts, Users, MembershipTiers, Customers, PriceRules, FixedSchedules, Bookings, BookingPriceDetails, Payments, BankTransactions, RefundRequests, PointTransactions, SystemSettings, AuditLogs, DataProtectionKeys, BookingCodeSequences, ExternalLogins, VerificationChallenges. Đúng 19 bảng theo v2.3.
### 5.2. Enum
Dùng danh mục DATABASE_DESIGN §3, string conversion + CHECK. Không dùng ordinal enum cho persistence/API.
### 5.3. Fluent API
Mỗi entity một IEntityTypeConfiguration; ToTable, keys, lengths, required/optional, precision, datetime2(0), rowversion, enum conversion, FK NoAction, indexes/filter/include/check theo schema. AppDbContext duy nhất trong Infrastructure triển khai IDataProtectionKeyContext từ Microsoft.AspNetCore.DataProtection.EntityFrameworkCore 8.0.30. Map tường minh entity DataProtectionKey chính thức vào DataProtectionKeys, gồm Id int IDENTITY, FriendlyName nvarchar(200) NULL và Xml nvarchar(max) NULL. Không tạo entity Domain trùng hoặc context thứ hai. AZ-003.5 kiểm mapping/interface; in-memory MVC smoke giữ chạy độc lập DB. Factory/context ngắn hạn; design-time factory không mở kết nối. Application chỉ interface/DTO/Result. AZ-003.5 kiểm metadata và offline DDL, không tạo migration hay chạy SQL. Xác minh constraint thật ở AZ-004/05.
### 5.4. Migration
InitialCreate ở AZ-004, tạo từ EF model v2.3 cho 19 bảng; review generated SQL và idempotent script trước apply DB dev/test. Không dùng DDL ALTER DB legacy, EnsureCreated hoặc reset DB không được duyệt. Không default timestamp OS.
### 5.5. SystemSettings
11 keys/miền tại DATABASE_DESIGN §6. Cache 60s cho read/preview, invalidate khi đổi; mutation đọc lại dữ liệu và snapshot trong transaction. MinDurationMinutes read-only 60.
### 5.6. Seed
Theo DATABASE_DESIGN §6 và Overview §8. Dev/staging cô lập dùng 11 accounts + walk-in và opening ledger, 6 giá seed. Customer mẫu có verified contact giả theo DB §6; không seed Google identity hoặc OTP secret; production bị chặn trên .NET 8, không seed demo. Không seed giao dịch thật. Seed idempotent, không ghi đè dữ liệu đã thay đổi.

## 6. Thiết kế tầng Application và dịch vụ nghiệp vụ
### 6.1. Thành phần dùng chung
Tái sử dụng Result<T>, structured Error, IClock (DateTimeOffset), ICurrentUser scoped đã có ở AZ-002; kiểm chữ ký thực tế. DTO input không nhận giá/cọc/trạng thái/quyền quyết định từ client. Validate DTO, actor/scope, idempotency, lấy khóa rồi đọc lại trạng thái, tính rule, lưu và commit; notify sau commit. Application định nghĩa hợp đồng service/repository/unit-of-work cần thiết, rule thuần; Infrastructure hiện thực persistence, EF context/transaction không rò vào Application. Không generic repository/mediator nếu không cần. Mọi async nhận CancellationToken.
### 6.2. BookingService
FR-BKG, BR-01..06, UC-12/13/21/24. Preview read-only dùng TimeProvider/IClock và policy hiện hành; kết quả chỉ ước tính. CreateBookingAsync: authorize actor, tự resolve Customer own ID hoặc scope operations; normalize request key/payload; transaction theo DB §5, đọc branch/court/customer/rules/settings mới, check active, time/lead, overlap/gap và Pending limit, tính giá, allocate code, PayRef/account snapshot nếu chọn bank, policy snapshot, status Pending/Confirmed hoặc CheckedIn walk-in, snapshot blocks Revision=1, audit/receipt; commit rồi signal. Không kiểm Customer bằng Operations branch policy. Reschedule: R1, khóa khách và cả sân cũ/mới, kiểm cùng branch/duration, không Fixed/WalkIn; giữ mã, policy/account, reprice, new revision, refund dư nếu có, recalc D/H khi thiếu cọc; notify cả ngày cũ/mới. Cancel: R1/R2, refund obligation atomic, không dùng Gap Rule khi hủy. Không đưa terminal về Pending.
- D-22 / FR-BKG-10 / FR-POR-11…13: validate ContactName/Phone; Online cần phone, quầy/hệ thống có thể không có (gồm walk-in khách lẻ). Lưu snapshot khi tạo, không sửa trong Reschedule. Với tùy chọn đổi số, dùng actor Cookie đã xác thực lại và proof SMS ChangePhone gắn đích/draft; chuẩn hóa rồi lấy lock định danh + User trước lock Customer/Court theo DB §5. Re-read proof, quyền, uniqueness và tính lại lịch/giá, rồi commit Booking, consume challenge, verified phone và SecurityStamp trong cùng transaction. Mọi lỗi rollback cả bốn; cùng receipt trả cùng Booking. Invalidate phiên/notify sau commit. Không ghi hash/token vào receipt. Nếu checkbox tắt hoặc không đổi số đã verified, luồng tạo Booking không đụng hồ sơ.
### 6.3. PricingService / PricingCalculator
BR-07..11. Pure calculation: từng block 30 phút đúng DayType và active rule; PricePerHour/2 giữ 0.5 VND; round tổng Original rồi round Final AwayFromZero; cọc ceil tới 1000 và cap Final; walk-in cọc 0. Tính bằng decimal, không float. Thiếu/overlap rule lỗi PRC_NOT_COVERED/PRC_OVERLAP. Save bộ giá nguyên tử, deactive old + insert new, check coverage 360..1440, mốc 30, audit. Không dùng cache giá cho mutation. Snapshot và revision theo DB §2.
### 6.4. BranchCourtService / UserService / CustomerService
FR-BC/USR/CUS/TIER/SET. Admin mọi branch, Manager chỉ branch mình và Staff, Staff operations, Customer own. Không gán quyền từ DTO. Customer scope và exact-phone lookup tối thiểu theo R3; chỉ Admin soft-delete. Account/Customer service giữ verified contacts theo R6; CRUD thường của Admin/Manager/Staff không được ghi đè, xóa hoặc thay email/SĐT trên Customer có UserId, gắn User, đặt/sao chép PhoneVerifiedAt hoặc EmailVerifiedAt, hay đổi đích OTP khôi phục. Chỉ luồng reauth của chủ tài khoản và xác minh đích mới được thay liên hệ tài khoản. Hồ sơ chưa liên kết vẫn quản lý theo R3, không được dùng cho đăng nhập. Booking.ContactPhone đã lưu độc lập với CRUD hồ sơ. Walk-in singleton immutable. Đổi trạng thái branch/court/tài khoản nhận phải kiểm đơn/giao dịch mở dưới khóa, audit lifecycle. Không đổi Court.BranchId. User lock/password/role update SecurityStamp, rowversion; không tự nâng quyền. Tier/settings validation theo R2 và DB §6.
### 6.5. FixedScheduleService
FR-FIX/BR-18/19: tạo 4 occurrence cách 7 ngày, StartDate đúng thứ, kiểm từng occurrence, ghi skipped mã lỗi, atomic batch, rollback nếu tất cả fail. Idempotency receipt lưu IDs/skipped; khóa resources sorted, unique FixedScheduleId+StartTime. Hủy chỉ đơn tương lai Pending/Confirmed, refund theo R2, giữ đơn quá khứ/terminal; deactivate fixed. Gia hạn là Could, không tự gia hạn. Không cho đổi từng đơn Fixed.

Kiểm trùng chuỗi dưới khóa Court theo đúng sân, thứ, hai mốc giờ, khoảng ngày giao nhau và lịch active chưa qua EndDate theo ngày Việt Nam. Giao một phần khung giờ được kiểm độc lập trên từng booking. Hủy lịch active với 0 booking đủ điều kiện vẫn deactivate, ghi audit và durable receipt cùng transaction, giữ nguyên mọi booking con và không tạo RefundRequest. Đối chiếu xác nhận preview và RowVersion trước thay đổi. Replay hợp lệ trả kết quả gốc, yêu cầu mới hủy lịch inactive bị từ chối.
### 6.6. PaymentService / RefundService / Lifecycle
BR-12..14/22/23. RecordDeposit: Pending đúng hạn, amount>0 cap Final, ledger append-only, đủ net -> Confirmed; Online manual chỉ <=D và <H. Check-in cửa sổ R1, race NoShow cùng lock. Complete: CheckedIn, ghi Final nếu thiếu, đủ net thì CompletedAt và Loyalty cùng transaction; không Payment 0. Cancel/NoShow/expiry tạo nghĩa vụ hoàn theo R2, không ghi ledger refund trước thực trả. Request/Approve/Reject/SettleRefund: XOR nguồn, Staff request, Manager/Admin approve/settle, scope đúng, amount/reservation cap, reference, SettledAt, method, rowversion, receipt; chỉ settlement booking ghi Payment Refund, bank chưa hạch toán tăng RefundedAmount. Điều chỉnh Completed có chứng từ và audit, không reopen. Mọi state transition kiểm R1 và SRS §6.2.
### 6.7. LoyaltyService
BR-15..17: lock Customer trước Booking, target=floor(min(PaidAmount,FinalAmount)/10000) với Completed thường, 0 khách lẻ; Award positive một lần lúc complete, adjustment delta khác 0 có key unique. TotalPoints=SUM toàn bộ ledger, manual âm không vượt Opening+Manual nonbooking, không làm mất điểm booking; nâng hạng không hạ. Không thêm zero point transaction. Hoàn ngoài ledger không ảnh hưởng điểm. --verify đối soát theo target/ledger chứ không đếm một Award trên mọi Completed.

## 7. Thiết kế tầng Web

### 7.1. Controller, route và chính sách
Dùng attribute routing. **Mặc định mọi endpoint yêu cầu đăng nhập** (`FallbackPolicy`); trang công khai ghi rõ `[AllowAnonymous]`.

| Controller | Route gốc | Chính sách | Ghi chú |
|---|---|---|---|
| `HomeController` | `/`, `/prices` | `AllowAnonymous` | Trang chủ, bảng giá công khai |
| `AccountController` | `/account/*` | Login/register/recovery, OIDC callback: `AllowAnonymous` với binding; profile/link: Customer owner; password: đã đăng nhập | Rate limit login/register/OTP; link xác thực lại cả hai phía. |
| `ScheduleController` (Ops) | `/ops/schedule` | `Operations` | Trang chứa lưới; dữ liệu qua `/api/schedule` |
| `BookingsController` (Ops) | `/ops/bookings/*` | `Operations` | Danh sách, chi tiết, hành động (POST) |
| `FixedSchedulesController` | `/ops/fixed-schedules` | `Operations` | – |
| `CustomersController` (Ops) | `/ops/customers` | `Operations` | R3; soft-delete Admin only |
| `BookingReversalsController` | `/ops/refunds` | `Operations` xem và yêu cầu, `ManagerUp` duyệt/từ chối/xác nhận thực trả | R2/R3 |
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
CRUD danh mục dùng form truyền thống: (1) `GET` hiển thị form (ViewModel gồm dữ liệu + danh sách chọn); (2) `POST` → FluentValidation tự chạy → `ModelState` lỗi trả lại view (giữ dữ liệu); (3) gọi service, `Result` lỗi → `ModelState.AddModelError(field, message)`; (4) thành công → `TempData["Toast"]` rồi `RedirectToAction`. Danh sách phân trang phía server (`PagedResult<T>`, 20 dòng/trang), tham số lọc trên query string; **không** tin tham số phạm vi; nếu truyền branch trái quyền trả 403.

### 7.3. Layout, menu, thông báo, xác nhận
- `_Layout.cshtml` + `_Sidebar.cshtml`: menu dựng theo `User.IsInRole(...)`. *Ẩn menu chỉ là trải nghiệm, không thay phân quyền.* Huy hiệu số giao dịch đối soát tồn đọng cho Manager/Admin.
- `_Toast.cshtml`: đọc `TempData["Toast"]`, Bootstrap Toast, vùng `aria-live="polite"`, tự ẩn sau 5 giây (lỗi giữ lâu hơn).
- Xác nhận phá hủy: `data-confirm="Hủy đơn BK…? Bạn sẽ mất cọc 60.000 ₫"`; `confirm-modal.js` chặn gửi, mở modal, gửi khi đồng ý. Nội dung xác nhận **do server sinh** (số tiền hoàn/mất tính bằng quy tắc hoàn R2).
- Nút gửi: `data-busy-text="Đang xử lý…"`, vô hiệu sau lần bấm đầu (FR-PAY-02).
- `CultureInfo("vi-VN")` cố định; tiền hiển thị bằng helper `Money.Format(decimal)` → `1.234.000 ₫`.

### 7.4. Lưới lịch sân (`/ops/schedule`)
**Hợp đồng dữ liệu** `GET /api/schedule?branchId=1&date=2026-11-25` (Operations; 403 nếu `branchId` trái quyền):
```json
{
  "branchId": 1, "date": "2026-11-25",
  "openMinute": 360, "closeMinute": 1440, "slotMinutes": 30,
  "serverNow": "2026-11-25T14:07:00",
  "courts": [ { "id": 11, "name": "Sân 1", "type": "Standard" } ],
  "bookings": [
    { "id": 501, "code": "BK20261125-001", "courtId": 11,
      "startSlot": 20, "spanSlots": 4, "status": "Confirmed",
      "customer": "Nguyễn Văn An", "phone": "0901234567",
      "final": 198000, "paid": 60000, "version": "AAAAAAAAB9E=" }
  ]
}
```
`startSlot = (startMinute − 360) / 30`; `spanSlots = duration / 30`. Một truy vấn lấy sân + đơn trong ngày (loại `Cancelled`), chiếu thẳng sang DTO để tránh N+1 và giữ p95 ≤ 300 ms. Không dùng ETag/rev trong v1.0; fetch lại khi có invalidate, fallback polling.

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
| 1 | Lưới sân trống tại `/portal/search` | Branch/ngày, slot 30 phút liên tục, label trạng thái và keyboard/touch. Hiện sân, giờ/thời lượng, giá gốc/giảm/tổng/cọc. Tiếp theo tạo draft, chưa ghi Booking. |
| 2 | Form `/portal/booking/confirm` | Chi nhánh, sân, ngày/lịch/thời lượng, tên và phone liên hệ, ghi chú, giá/cọc/phương thức, chính sách hủy/hoàn. Tự điền phone nếu hồ sơ có, cho sửa, để trống khi thiếu. Checkbox luôn hiện và tắt mặc định; nếu cần cập nhật hồ sơ, hiển thị OTP SMS inline và giữ draft. |
| 3 | Thanh toán | VietQR với PayRef/remaining/D/H hoặc xác nhận tại quầy; giữ mục 18.8 và R1. Cọc 0 đi thẳng kết quả. |
| 4 | Kết quả | Mã đơn, sân, giờ, người liên hệ, phone, tổng/cọc và tình trạng; PRG sang chi tiết đã commit. Đơn của tôi là màn hình riêng. |

Draft phía server trong cache/session có TTL, khóa vào Customer + session, chỉ truyền ID mờ chống đoán, không giữ slot, không thêm bảng. Cache dùng chung khi chạy nhiều instance; bảo vệ truy cập/PII, xóa khi hết hạn/hoàn tất, không dùng URL chứa liên hệ/OTP. Đổi draft hoặc đích sau khi xác minh yêu cầu proof mới nếu binding thay đổi. Back/OTP/lỗi xung đột giữ input hợp lệ, làm mới availability/price, vẫn kiểm toàn bộ lúc submit. Mọi `{id}` kiểm Customer owner; truy cập đơn/draft người khác trả 404. Không nhận CustomerId, giá hoặc trạng thái đưa ra quyết định từ client.

### 7.7. Ràng buộc giao diện do CSP
`style-src 'self'` và `script-src 'self'` (mục 8.5): không dùng `style="..."` và `onclick="..."` trong HTML; màu trạng thái dùng class; vị trí động đặt bằng CSSOM trong JS; mọi script là file tĩnh trong `wwwroot/js`. Bootstrap, Chart.js, SignalR client **tự host** trong `wwwroot/lib` (không CDN). Mã QR do server trả PNG cùng nguồn nên không cần nới `img-src`.

### 7.8. Hợp đồng API JSON và ánh xạ lỗi
| Endpoint | Method | Vai trò | Mục đích |
|---|---|---|---|
| `/api/schedule` | GET | Operations | Dữ liệu lưới (7.4) |
| `/api/pricing/preview` (Operations), `/portal/pricing/preview` (Customer) | POST | Theo policy của từng route | Dùng chung bộ tính giá. Portal xác định khách từ phiên và không nhận CustomerId. |
| `/api/availability` | GET | Customer | Lưới sân theo chi nhánh và ngày. Chỉ trả thông tin sân và trạng thái ô. Operations tiếp tục dùng `/api/schedule`. |
| `/portal/booking/draft` | POST | Customer | Lưu draft và preview; chưa giữ sân. |
| `/portal/booking/confirm` | GET/POST | Customer | Xem form và xác nhận bằng key idempotency; commit rồi PRG. |
| `/portal/booking/contact/send`, `/portal/booking/contact/google` | POST | Customer | Gửi hoặc gửi lại ChangePhone SMS sau xác thực chủ tài khoản. Proof gắn với số đích, draft và phiên. |
| `/portal/booking/receipt?key=…` | GET | Customer | Đọc kết quả từ receipt đã commit theo quyền chủ đơn hiện tại. Sau khi đổi số, chủ đơn đăng nhập lại để đọc kết quả. |
| `/account/login`, `/account/register`, `/account/recovery` | GET/POST | Guest | Form local theo R6; recovery trả kết quả khởi tạo đồng nhất. |
| `/account/google/start`, `/signin-google` | POST / GET callback | Guest hoặc Customer link | Start có antiforgery; callback xác minh correlation, state, nonce và code. |
| `/account/verification/send`, `/resend`, `/verify` | POST | Guest flow hoặc Customer owner | Purpose do endpoint/luồng quyết định; giấy xác minh gắn session và thao tác. |
| `/account/profile/contact`, `/account/methods/unlink` | POST | Customer | Reauth, verified contact hoặc proof link, kiểm phương thức cuối, stamp. |
| `/api/customers/search?q=` | GET | Operations | Gợi ý khách (≤ 10), che bớt SĐT trong log |
| `/ops/bookings` | POST | Operations | Tạo đơn tại quầy |
| `/ops/bookings/walk-in` | POST | Operations | Nhận sân nhanh |
| `/ops/bookings/{id}/payments` | POST | Operations | AZ-016 chỉ ghi cọc, có `idempotencyKey`, `rowVersion` và antiforgery. Thu tay BankTransfer theo quyết định AZ-016 cho D-17b/R2. |
| `/ops/bookings/{id}/payments/receipt` | POST | Operations | Tra cứu chỉ đọc receipt của người thao tác hiện tại theo đơn và `idempotencyKey`, có antiforgery. Chưa thấy receipt không xác nhận yêu cầu trước đã thất bại. |
| `/ops/bookings/{id}/check-in` | POST | Operations | Check-in, có `idempotencyKey`, `rowVersion` và antiforgery. |
| `/ops/bookings/{id}/cancel`, `/portal/bookings/{id}/cancel` | GET/POST | Operations / Customer | Xem trước và xác nhận hủy. Portal trả 404 với đơn ngoài quyền sở hữu. Hai POST dùng version, key và số tiền đã xác nhận để phát hiện thay đổi kể từ lần xem trước. |
| `/ops/bookings/{id}/reschedule`, `/portal/bookings/{id}/reschedule` | POST | Operations / Customer | Đổi lịch theo phạm vi và chính sách. |
| `/ops/refunds`, `/ops/refunds/{id}` | GET | Operations | Lọc và phân trang sau khi giới hạn theo chi nhánh. Branch null chỉ Admin thấy. |
| `/ops/bookings/{id}/refunds/request`, `/ops/bank-transactions/{id}/refunds/request` | POST | Operations / ManagerUp | Tạo Pending theo nguồn XOR. Với đơn đang hoạt động Staff chỉ được yêu cầu trong trần `max(0, PaidAmount - FinalAmount - ReservedRefund)`. Manager/Admin xử lý yêu cầu từ nguồn ngân hàng theo R4. |
| `/ops/refunds/{id}/approve`, `/reject`, `/settle` | POST | ManagerUp | R2/R3, đúng nguồn/scope |
| `/ops/invoices/{id}`, `/ops/invoices/{id}/print` | GET / POST | Operations | Xem trước A5/80 mm. POST ghi lần phát hành `Invoice.Print` theo key, đếm trong khóa Booking. Hộp thoại in do người dùng mở. |
| `/portal/bookings/{id}/qr.png` | GET | Customer | Mã VietQR của đơn mình |
| `/portal/bookings/{id}/payment-status` | GET | Customer | Trạng thái thanh toán (polling) |
| `/reports/data/{kpi, daily, branches, courts, top-customers}` | GET | ManagerUp | Dữ liệu cho Chart.js |
| `/webhooks/bank/{provider}` | POST | Khóa API | Thông báo chuyển khoản (mục 18.6) |

Mọi request ghi dùng cookie đều mang token chống CSRF qua header `RequestVerificationToken` (từ thẻ meta, nạp bởi `http.js`).

Các form AZ-018 gửi token chống CSRF trong form body. Mutation dùng chung bucket `booking-settlement` với quyết toán. Tra cứu biên nhận bằng POST `/receipt` dùng `booking-settlement-status`, chỉ đọc. Chưa thấy biên nhận vẫn cần đối soát chứng từ trước khi ghi lại. Audit `Invoice.Print` ghi việc phát hành để in, không xác nhận kết quả tại máy in.

Khi xác nhận khoản đã thực trả trước đó, Manager/Admin nhập giờ Việt Nam trên chứng từ đã đối chiếu. `SettledAt` và `PaymentTime` ghi cùng thời điểm thực trả. `ResolvedAt` và audit ghi thời điểm thao tác. Giờ thực trả phải từ lúc duyệt đến lúc ghi sổ.

**Ánh xạ `Result` → HTTP** (một hàm `Problem(Result)` dùng chung):
| Mã lỗi nghiệp vụ | HTTP | Ghi chú |
|---|---|---|
| `VAL_*`, `AUTH_OTP_INVALID`, `BKG_CONTACT_REQUIRED`, `BKG_OUTSIDE_HOURS/INVALID_MINUTE/DURATION_*/PAST/GAP_30`, `PRC_*`, `PAY_EXCEEDS`, `FIX_ALL_CONFLICT` | 422 | Lỗi dữ liệu/nghiệp vụ, có `field` nếu gắn được với trường |
| `BKG_OVERLAP`, `BKG_CONCURRENCY`, `BKG_INVALID_STATE`, va chạm `RowVersion`, `CUS_PHONE_DUP`, `CUS_CONTACT_DUP`, `IDEMPOTENCY_CONFLICT` | 409 | Xung đột trạng thái – client làm mới |
| `BKG_FORBIDDEN`/`ForbiddenException` | 403 | Ghi audit |
| Không tìm thấy hoặc ngoài phạm vi sở hữu | 404 | – |
| `RATE_LIMITED`, `AUTH_OTP_LIMIT` | 429 | Kèm `Retry-After` |
| Ngoại lệ không lường | 500 | `ProblemDetails` chung, **không** lộ chi tiết, có `traceId` |

```json
{ "type": "urn:aerozone:error:BKG_GAP_30", "title": "Khoảng trống 30 phút", "status": 422,
  "detail": "Lịch đặt này để lại khoảng trống 30 phút không thể sử dụng...",
  "code": "BKG_GAP_30", "field": "end", "traceId": "00-4bf9…" }
```

## 8. Thiết kế bảo mật

### 8.1. Đăng nhập
```csharp
[HttpPost("account/login"), AllowAnonymous, ValidateAntiForgeryToken, EnableRateLimiting("login")]
public async Task<IActionResult> Login(LoginVm vm, string? returnUrl, CancellationToken ct)
{
    var r = await _auth.LoginAsync(vm.Identifier, vm.Password, ClientIp(), ct);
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
        new AuthenticationProperties { IsPersistent = persistent, ExpiresUtc = persistent ? _clock.Now.ToUniversalTime().AddDays(14) : null });

    if (u.MustChangePassword) return RedirectToAction(nameof(Password));
    return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : HomeFor(u.Role));   // chống open redirect
}
```
**`AuthService.LoginAsync`** chuẩn hóa và tìm username, email/SĐT đã xác thực của Customer theo R6; gom UserId, chỉ xử lý đúng một kết quả. Không tìm thấy, mơ hồ, inactive hoặc Google-only đi qua kiểm BCrypt giả và trả lỗi chung; kiểm LockoutEnd, tăng số sai nguyên tử và set lockout theo settings; đúng thì ghi LastLoginAt/audit, reset bộ đếm và rehash khi cần. Dùng cùng chuẩn hóa dưới lock khi đăng ký/thay định danh; không chọn bừa giữa username và liên hệ trùng. Nhân sự chỉ qua username.

**Google OIDC** tại Web dùng middleware chuẩn, authorization code flow với PKCE, state/correlation, nonce, HTTPS redirect URI chính xác và return URL nội bộ. Validate chữ ký qua discovery/JWKS, issuer, audience và hạn trước khi xử lý subject; scope tối thiểu openid, email, profile khi cần tên. Callback mode login/register/link gắn phiên và private state, chứng minh fresh Google cho link; link cần recent reauth tài khoản AeroZone, subject chưa thuộc User khác. Không lấy Role từ claim, không lưu access/refresh token/ID token vào cookie hoặc DB. Đọc bằng Provider+subject; User phải active Customer và đáp ứng lockout. Chỉ chấp nhận email đã verified khi Google có thẩm quyền xác nhận theo hướng dẫn Google (`@gmail.com` hoặc Workspace với `hd`); tài khoản Google dùng email bên thứ ba xác thực qua Email OTP hoặc SĐT qua SMS khi chưa có liên hệ verified. Đăng ký local/Google tạo User và Customer Đồng/0 cùng transaction, thêm ExternalLogin khi có. Chỉ persist liên hệ đã verified, ghi timestamp trong transaction. Rollback toàn bộ khi trùng đích/subject. Mật khẩu local được gửi ở bước hoàn tất và băm dưới chính sách §8.3, không lưu mật khẩu vào draft. Màn hình login có định danh/mật khẩu, Remember Me chỉ Customer và nút Google; register chọn email/SĐT hoặc Google với họ tên và xác nhận mật khẩu local; màn hình OTP có đích đã che, hết hạn/đếm resend và lỗi chung. [Google OpenID Connect](https://developers.google.com/identity/openid-connect/openid-connect) · [Verified email](https://developers.google.com/identity/gsi/web/guides/verify-google-id-token)

**Hợp đồng Application**: `AuthenticationService` resolve local và xử lý Google subject đã validate; `RegistrationService` commit account/profile; `AccountContactService` reauth/cập nhật contact, link/unlink; `VerificationService` quản lý challenge và proof; `BookingService` sử dụng proof đúng purpose. Web sở hữu OIDC/cookie/antiforgery; Infrastructure sở hữu Persistence và adapter outbound; Application không nhận HttpContext, OAuth token hay DbContext.

### 8.2. Cookie phiên và vô hiệu phiên
```csharp
public static void Configure(CookieAuthenticationOptions o)
{
    o.Cookie.Name = "__Host-aerozone";                       // tiền tố __Host- bắt buộc Secure + Path=/ + không Domain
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
`SecurityStamp` được **đổi** khi: đổi/đặt lại mật khẩu, khóa tài khoản, đổi vai trò/chi nhánh, thay định danh đăng nhập hoặc link/unlink phương thức. Bộ đệm 60 giây bảo đảm "phiên vô hiệu trong ≤ 60 giây" (FR-AUTH-04). Khi bật lưu khóa DB ở mốc sau AZ-003.5, Web cấu hình PersistKeysToDbContext<AppDbContext> cùng cơ chế mã hóa khóa at rest và kiểm chứng cả hai. Lưu khóa trong SQL Server không tự cấu hình mã hóa khóa.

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
**Ba lớp thực thi:** UI, endpoint, service. Giữ implementation ICurrentUser đã test ở AZ-002; claim missing/invalid/duplicate hoặc role/branch/customer không hợp lệ => danh tính rỗng, từ chối quyền. Policy RequireRole cần kiểm identity hợp lệ và security stamp/active theo DB, không chỉ tin role claim; không parse bằng int.Parse/Enum.Parse hoặc mặc định Admin. Branch scope theo R3, Customer owner scope riêng. Worker dùng SystemActor nội bộ có capability hẹp, ActorRole=System, không cấp role Admin/cookie và không lấy quyền từ client.

**Kiểm thử phân quyền tự động** (`AuthorizationMatrixTests`): (a) duyệt `EndpointDataSource`, khẳng định **mọi** endpoint có `[Authorize(Policy)]` hoặc `[AllowAnonymous]` tường minh; (b) bảng RBAC SRS mục 10 (21 dòng × 4 vai trò) gọi endpoint đại diện với cookie của từng vai trò qua `WebApplicationFactory`; (c) IDOR: khách A truy cập `{id}` của khách B ở **mọi** route portal; (d) Manager đổi `branchId` trên mọi route có tham số này.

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
Phía sau Nginx/IIS phải bật `UseForwardedHeaders` (đặt **đầu tiên**, khai báo `KnownProxies`) để `Ip(ctx)` là IP thật; nếu không mọi người dùng chung một IP và bị chặn lẫn nhau. Thêm partition độc lập send/verify OTP theo IP tin cậy và UserId (flow tạm khi chưa có account), áp dụng cả ngưỡng IP và tài khoản; giữ quota đích/mục đích ở DB và quota tích lũy xuyên resend. Cấu hình và đo giới hạn IP/tài khoản tại AZ-007, không tạo lại limiter theo challenge.

### 8.7. Bí mật, cấu hình, quyền CSDL
- Chuỗi kết nối, khóa webhook, mật khẩu SMTP, Google client secret, OTP HMAC keys theo KeyVersion, Email/SMS credentials, `SEED_ADMIN_PASSWORD`: biến môi trường hoặc User Secrets; không commit; `appsettings.json` chỉ chứa giá trị không nhạy cảm.
- Hai tài khoản SQL: **ứng dụng** (`SELECT/INSERT/UPDATE` trên bảng cần thiết; **không** `DELETE` với `Customers`, `Bookings`, `Payments`, `BankTransactions`; không DDL) và **migration** (quyền DDL, chỉ dùng khi triển khai).
- Cổng 1433 chỉ mở cho máy chủ ứng dụng; `TrustServerCertificate=True` **chỉ** ở Development.

### 8.8. Audit
Theo DECISIONS R5 và DB §2 AuditLogs. Thành công cùng transaction nghiệp vụ; lỗi/denied ghi context riêng sau rollback với Outcome tương ứng. Actor ID/username/role/branch snapshot, action, entity, correlation, local time, IP nếu có, JSON old/new đã redact. Không ghi raw payload/secret/password/OTP/CodeHash/security stamp/OAuth token/full PII. Receipt idempotency dùng metadata trên audit thành công, result IDs an toàn. Giữ lifecycle branch/court và receipt cần thiết lâu dài; retention khác >=12 tháng.

### 8.9. OTP lifecycle (FR-AUTH-14…17, BR-26/27, DC-13/15)
1. Chuẩn hóa đích, resolve User hoặc flow đăng ký, ràng buộc challenge với session bí mật phía server và thao tác. FlowHash băm từ nonce ngẫu nhiên của phiên/flow. OperationHash băm payload canonical phạm vi thao tác, gồm purpose, đích, User/session và draft ID/phiên bản khi có. Dùng encoding không nhập nhằng; client không được chọn tùy ý purpose/đích đã bind hoặc sửa proof.
2. Khóa theo DB §5, kiểm IP/tài khoản, cooldown và tối đa 5 reservation / cửa sổ trượt một giờ theo đích + purpose. Enforce server-side tối thiểu 30 giây từ CreatedAt của reservation gần nhất theo đích/channel/purpose, kể cả lần lỗi hoặc timeout. Nếu flow có challenge đã gửi, thời điểm sớm nhất còn phải đạt NextResendAt của challenge đó. Giữ một reservation gửi đang xử lý cho flow trong DB, có timeout hữu hạn. Sinh sáu chữ số bằng CSPRNG. Khi resend, loại mã trùng với mã còn mở bằng phép so sánh HMAC với dữ liệu đã lưu. Ghi HMAC-SHA-256 theo KeyVersion trên mã và scope gồm FlowHash, OperationHash, channel, purpose, đích và CreatedAt. HMAC key ngoài Git và so sánh constant-time. Không giữ code thô sau gửi; giữ key cũ đến khi challenge liên quan hết hạn.
3. Gọi Email hoặc SMS provider ngoài transaction với timeout và correlation/idempotency khi hỗ trợ. Provider chấp nhận mới ghi SentAt, ExpiresAt=SentAt+15 phút, NextResendAt=SentAt+30 giây; promote đúng reservation hiện hành, còn hạn và chưa bị đóng/thay theo correlation dưới khóa. Vô hiệu challenge cũ trong cùng transaction promote. Lỗi/timeout đóng reservation hoặc để hết lease thu hồi; giữ mã cũ, tính suất gửi và không promote callback trễ từ reservation bị thay. Không retry mù khi chưa biết provider đã nhận.
4. Verify dưới khóa kiểm owner/session/đích/channel/purpose/operation, rowversion, SentAt, now < ExpiresAt, chưa consume/invalidate và số sai <5. Khi mã sai trên challenge hợp lệ, tăng FailedAttempts nguyên tử và invalidate ở lần sai thứ năm trong cùng transaction. Commit cập nhật trước khi trả Result thất bại, không dùng nhánh rollback mutation cho kết quả sai mã. Cửa sổ gửi/limiter tích lũy không reset khi resend. Nếu tách bước verify với confirm, cấp proof ngắn hạn bảo vệ kiểu opaque gắn session, challenge ID, rowversion và thao tác, hết hạn cùng challenge. Resend/invalidate làm proof cũ mất hiệu lực; conditional consume chỉ trong transaction thực hiện mutation khi toàn bộ binding còn hợp lệ. Mã đúng nhưng mutation lỗi không consume. Nếu Booking thất bại, rollback cả Booking, phone change, SecurityStamp và OTP consumption.
5. Email/SMS dùng `IEmailOtpProvider` và `ISmsOtpProvider` riêng, trả kết quả gửi đã che; Fake adapters và fake Google cho Dev/automated test, không bật Fake OTP ở Production. Test OTP đọc thông qua fake sink riêng. AZ-029 xác minh sender/domain, SMS brand/template/định tuyến, thông tin client/callback, chi phí, quota, SLA và điều kiện sử dụng/gửi thật. Cleanup challenge theo DATABASE_DESIGN §2.19 với quyền kỹ thuật riêng. Giữ toàn bộ reservation của cửa sổ quota và cooldown, gồm cả gửi lỗi và timeout. Audit chỉ actor, purpose, kết quả và mã lỗi đã redact.

## 9. Đồng thời và giao dịch
### 9.1. Kịch bản
Race same-slot, Pending cùng customer nhiều sân, reschedule hai sân, duplicate submit, fixed retry, webhook vs worker vs check-in, simultaneous complete/refund/point, bank/account config change. Thêm race resend/consume OTP, link cùng subject, tranh định danh giữa signup/contact change và lỗi đổi số khi xác nhận booking. DB unique chỉ là safety net, không chứng minh overlap.
### 9.2. Serializable và khóa
[DATABASE_DESIGN §5](DATABASE_DESIGN.md#5-transaction-và-idempotency) là nguồn chuẩn duy nhất. Dùng `sp_getapplock` với owner Transaction, lấy các khóa cần thiết theo thứ tự sau.

**Configuration → định danh xác thực chuẩn hóa, đích OTP và flow → User → Branch → Customer → Court → FixedSchedule → Booking → BankTransaction → RefundRequest → BookingCodeSequence.**

Các key định danh/đích/flow được hash và sắp ổn định. Các khóa cùng cấp ID hoặc ngày được lấy theo thứ tự tăng dần. Đăng ký, account linking, đổi liên hệ và đặt sân kèm đổi phone tuân theo cùng thứ tự. Không lấy khóa cấp trước sau khi đã lấy khóa cấp sau. Lấy ID ứng viên trước transaction, đọc lại sau khi khóa, retry từ đầu nếu quan hệ thay đổi. Dùng index CourtId/StartTime cho overlap. Khóa Customer trước khi kiểm Pending count hoặc ghi điểm. Shared lock cho config/branch read khi phù hợp theo §5.
### 9.3. Retry
Fresh DbContext + transaction cho mỗi lần thử, tối đa 3 retry lỗi transient/deadlock/lock timeout; không retry lỗi business; giữ key/hash. Không dùng cùng context đã lỗi. Audit/receipt/ledger/state atomic. Notify sau commit, lỗi notify không rollback nghiệp vụ. Có thể phục hồi sau mất kết nối bằng receipt/inbox.
### 9.4. Optimistic concurrency và idempotency
RowVersion cho mutation đối tượng có rv; stale UI -> 409, refresh; recheck trong transaction. Idempotency theo actor+operation+key+canonical hash, quyền trước replay, receipt audit unique; khác payload 409 IDEMPOTENCY_CONFLICT. Webhook unique Provider+ProviderTxnId, duplicate không đổi status; Payment.BankTransactionId filtered unique. Point Award unique Kind=Award, adjustment unique key. Không dùng lookup key toàn cục không scope.
### 9.5. BookingCode
BookingCodeSequences theo ngày chơi lúc tạo, atomic update/insert dưới lock sequence, code BKyyyyMMdd-seq:D3, width tối thiểu, không đổi khi reschedule. Không SELECT MAX BookingCode.
### 9.6. SQL verification
50/1000 concurrent same slot exactly 1 success, 0 overlap; nhiều sân cùng customer không vượt Pending; webhook 20 lần một ledger entry; crash/retry/worker/check-in/refund races; kiểm rollback, ledger/points/net, snapshot. Testcontainers SQL thật, không InMemory. NFR latency phải đo riêng, không lấy test pass làm số đo.

## 10. Tác vụ nền và đồng bộ thời gian thực

### 10.1. BookingMaintenanceWorker
PeriodicTimer 60 giây chạy ngay startup, batch candidate IDs; transaction per booking re-read và lock theo DB §5. R1: Online Pending now>=H; Counter/System Pending now>=Start -> Cancelled + refund toàn bộ đã thu trừ hoàn mở; Confirmed NoShow khi now>Start+grace hoặc now>=End -> hoàn dư ngoài cọc. Không đổi CheckedIn. Deterministic receipt hoặc state guard, audit atomic, signal sau commit. Workers:Enabled một instance. Bank Received worker riêng mỗi 1s (mục 18), không chung vòng 60s.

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
R5: doanh thu net PaymentTime local, ngoài ledger đối soát riêng; lượt/giờ chơi Completed theo StartTime; occupancy numerator phút booking CheckedIn/Completed cắt theo kỳ và now, denominator phút mở cửa khi branch/court active dựa trên lifecycle audit. Không dùng số sân active hiện tại nhân ngày cho kỳ lịch sử. N/A nếu mẫu số 0; top sân loại N/A; top khách Completed/net revenue loại IsWalkIn. Manager branch mình, branchId trái quyền 403. CSV Must, Excel Could.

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
Chỉ mục bổ sung: `IX_Payments_Time (PaymentTime) INCLUDE (BookingId, Amount, PaymentType)` và `IX_Bookings_Status_Start (Status, StartTime)` theo schema; INCLUDE bổ sung chỉ sau đo tải và quyết định schema.

- Phép tổng hợp chạy **trong SQL** (LINQ `GroupBy` → `SUM`), chiếu thẳng sang DTO, không tải bản ghi về bộ nhớ.
- Với Manager, `branchId` không truyền thì dùng branch hiện tại; nếu truyền trái quyền trả 403; service kiểm lại (FR-RPT-07).
- Khoảng ngày ≤ 366; `toExclusive = ngày cuối + 1` để không bỏ sót giao dịch trong ngày cuối.
- Bộ đệm `IMemoryCache`: khóa gồm **(vai trò, chi nhánh hiệu lực, tham số)**; 60 giây nếu kỳ chứa hôm nay, 10 phút nếu kỳ đã khép; invalidate khi ghi ledger/lifecycle/booking liên quan hoặc bỏ cache v1 nếu không bảo đảm đúng. Tuyệt đối không dùng khóa chỉ theo tham số (rò dữ liệu giữa chi nhánh).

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
  "Payment": { "BankTransfer": { "Enabled": false, "Provider": "fake", "WebhookApiKeys": [], "ReconcileMinutes": 5, "ProviderApiToken": "" } },
  "Smtp": { "Enabled": false, "Host": "", "Port": 587, "From": "" },
  "Serilog": { "MinimumLevel": { "Default": "Information", "Override": { "Microsoft": "Warning" } } },
  "ForwardedHeaders": { "KnownProxies": [ "127.0.0.1" ] }
}
```
Giá trị bí mật (chuỗi kết nối, khóa webhook, token API) lấy từ biến môi trường (`ConnectionStrings__Default`, `Payment__BankTransfer__WebhookApiKeys__0`…). Giá trị nghiệp vụ (tỷ lệ cọc, thời lượng…) nằm trong `SystemSettings` để Admin đổi không cần triển khai lại.

### 14.2. Container
AZ-004/05 thiết lập SQL Server 2022 Developer trong Linux container, host 127.0.0.1:14330 -> container 1433, volume persistent, secret SA/ứng dụng ngoài Git, health check. Kiểm port, không dừng MSSQLSERVER Windows. Web chạy local ở giai đoạn dev; app container khi cần, internal SQL host db:1433. Ghim image/tag/digest sau xác minh khả dụng; Docker build phải khớp global.json, restore locked mode. .NET 8 chỉ chạy demo cô lập. TLS proxy Nginx/IIS, staging DB certificate trusted và Encrypt=True; TrustServerCertificate=True chỉ Development. Migration riêng account/bundle, không app auto migrate. Chưa triển khai Compose tại AZ-003.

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
        with: { dotnet-version: 8.0.424 }
      - run: dotnet restore --locked-mode
      - run: dotnet build -c Release --no-restore -warnaserror
      - run: dotnet test -c Release --no-build --collect:"XPlat Code Coverage"
      - run: dotnet list package --vulnerable --include-transitive
      - run: dotnet publish src/AeroZone.Web -c Release -o out
```
Cổng chất lượng: test đỏ, độ phủ Application < 85%, hoặc gói có lỗ hổng High/Critical → **không merge** (NFR-MNT-04). CI chạy trên push main và PR nếu có; staging cô lập chỉ khi được duyệt; production bị chặn theo D-12. Coverage collector chỉ thêm khi đến AZ-005, không báo coverage chưa đo.

### 14.4. CLI --seed-only / --verify
Chạy trước Kestrel, scope riêng, nonzero exit nếu lỗi. Dev/demo cô lập có thể migrate bằng account được phép; staging/prod bundle migration riêng, seed không DDL. --verify theo R5 và DB §6: connectivity, applied migration, fixture theo môi trường, rule coverage, tier gốc, unique/overlap, snapshot current, PaidAmount ledger, refund obligations, bank amounts, total points/customer và booking target (zero/khách lẻ không Award), không password demo production, cấu hình bank đủ. Không dùng alias --verify-day10; không yêu cầu 213 tests. Chưa triển khai CLI tại AZ-003.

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
| Đơn vị | xUnit, FluentAssertions, NSubstitute | Bộ luật thuần (`BookingRules`, `GapRule`, `PricingCalculator`, `CheckCoverage`, `BookingStateMachine`, hoàn cọc, `PayRef`, VietQR), validator; test theo RTM | Mỗi commit |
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
| BR-25/27 | Login theo 3 định danh, Google có proof, đổi verified contact và stamp | Ambiguous login, insecure linking, mất phương thức cuối, đích trùng race và sai scope |
| BR-26 | Fake email/SMS, hết 30s resend, consume đúng một lần trên SQL | Sai 5 lần, quá 15 phút, suất thứ 6, lỗi gửi, cross-purpose/session và consume song song |
| BR-28/29 | Mobile grid, form giữ draft qua OTP, cập nhật phone cùng Booking | Tiếp theo không insert, sửa giá/CustomerId, slot xung đột, rollback, phone trùng/không verified |

AZ-003.5 chỉ kiểm metadata/DDL offline, kiến trúc và MVC smoke. AZ-006 kiểm resolution, local login/cookie và callback fake; AZ-007 dùng fake provider và SQL Server để kiểm registration/link/recovery, send/resend cạnh tranh cùng đích/flow, cooldown với timeout, callback trễ, verify/consume cạnh tranh, commit lần sai thứ năm và retention không làm giảm quota; AZ-009 kiểm contact ownership; AZ-012/AZ-015 kiểm snapshot Online/Counter; AZ-021/AZ-022/AZ-023 kiểm lưới/draft, transaction, thanh toán; AZ-028 chạy E2E/UAT-31…38; AZ-029 kiểm gate provider thật có phê duyệt.

### 15.3. Kiểm thử bảo mật bắt buộc
- Ma trận quyền 21 dòng × 4 vai trò; mọi endpoint có chính sách tường minh (8.4).
- IDOR: khách A/B ở mọi route (kể cả `qr.png`, `payment-status`); Manager chi nhánh 1 → dữ liệu chi nhánh 2 (kể cả đối soát chuyển khoản).
- CSRF: POST thiếu/sai token → 400.
- Đăng nhập: khóa sau 5 lần; thông điệp không lộ tài khoản; thời gian phản hồi tài khoản có/không tồn tại chênh lệch trong ngưỡng.
- XSS: tên khách và nội dung chuyển khoản chứa `<script>…` hiển thị dạng văn bản ở lưới, danh sách, hóa đơn, báo cáo, màn hình đối soát.
- Open redirect; cờ cookie; vô hiệu phiên; header CSP/HSTS/nosniff; không lộ `Server`/`X-Powered-By`; rate limit → 429; CSV injection.
- Webhook: sai/thiếu khóa → 401; quá 64 KB → 413; endpoint mô phỏng không tồn tại ngoài Development.
- Quét phụ thuộc (`dotnet list package --vulnerable`) và quét ảnh container ở CI.

## 16. Kế hoạch triển khai
ROADMAP.md tại root là kế hoạch theo ngày duy nhất. Ước lượng gốc 51–59 người-ngày (+/-30%); 30 ngày là mục tiêu RC tích cực, không phải cam kết. Mỗi ngày có bước rà soát, test và acceptance gate. PR tùy chọn theo ROADMAP.md. Chỉ chuyển mốc sau khi đạt tiêu chí nghiệm thu. Mỗi sprint kết thúc bản chạy được, staging từ khi có luồng đầu cuối.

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
- [ ] test nghiệp vụ (test theo RTM) + test mới xanh; độ phủ Application ≥ 85% khi có module, đo thực tế.
- [ ] `ConcurrencyTests` đạt trên SQL Server thật; truy vấn bất biến trả 0 dòng.
- [ ] Ma trận quyền và IDOR xanh; mọi endpoint có chính sách tường minh.
- [ ] Không còn tài khoản mật khẩu mặc định ở Production; `SEED_ADMIN_PASSWORD` đã dùng và đã bắt đổi.
- [ ] HTTPS + HSTS hoạt động; cookie `__Host-` đủ cờ; CSP không còn `unsafe-inline`.
- [ ] Tài khoản SQL ứng dụng không có DDL, không có `DELETE` trên bảng tài chính.
- [ ] Đã kiểm tra khôi phục từ bản sao lưu ít nhất một lần.
- [ ] `/health/ready` được giám sát; có cảnh báo.
- [ ] Real gate: đã quét mã QR bằng ≥ 3 app ngân hàng; đã chuyển thật số tiền nhỏ và đơn tự `Confirmed`; khóa webhook ngoài mã nguồn và đã thử xoay khóa.
- [ ] In thử hóa đơn A5 và 80 mm trên máy in thật của quầy.
- [ ] Đã chốt D-01…D-22; gate tích hợp thật tách riêng.
- [ ] Toàn bộ UAT theo gate demo/real đạt và được khách hàng/giảng viên xác nhận.

## 18. Thanh toán chuyển khoản tự động (FR-BNK-01…18, BR-24)
### 18.1. ADR-16
Fake provider mặc định trong dev/CI/demo; SePay ứng viên, xác minh ngân hàng/gói phí/contract auth, response, retry và API đối soát trước AZ-024. Không hardcode response 200/201. Real integration gate tách riêng.
### 18.2. Luồng tuần tự
Customer chọn bank nếu branch config đủ, create Pending + PayRef/account snapshot; QR số còn thiếu; webhook auth/parse -> durable inbox unique -> provider success <=3s; fast path hoặc worker Received -> reconcile atomic -> signal sau commit; browser poll 3s, không quyết định tiền. Không tạo QR nếu đủ/zero/ngoài hạn.
### 18.3. Dữ liệu
DB §2 Bookings, BankTransactions, Payments, RefundRequests, AuditLogs. Không RawJson chứa bí mật, lưu canonical hash + normalized fields. BankTransactionId automatic credit unique; ManualPaymentId liên kết duy nhất đến Payment thu tay hiện có. Payment BankTransfer có snapshot BIN/số tài khoản AeroZone; Cash để NULL cả hai. BIN inbox có thể NULL. Chi tiết và CHECK theo D-17b. Refund nguồn XOR. R4 định nghĩa state.
### 18.4. PayRef
AZ+8 alphabet 0123456789ABCDEFGHJKMNPQRSTVWXYZ, CSPRNG, unique retry, không PII. Normalize uppercase, bỏ space/hyphen chỉ trong candidate; biên rõ, nhiều mã khác nhau -> Unmatched. Không dùng PayRef làm auth.
### 18.5. VietQR
Server generate EMVCo/VietQR (tag 00 version, 01 dynamic 12, 38 NAPAS 247 A000000727/QRIBFTTA, 53 currency 704, 54 amount, 58 VN, 62/08 PayRef, 63 CRC16-CCITT), ASCII length/CRC, QRCoder nếu cần. Endpoint GET /portal/bookings/{id}/qr.png owner-only no-store, dùng account snapshot và remaining deposit. Validate vectors, test quét thật trước bật real provider. Không gọi dịch vụ ngoài mặc định.
AZ-023 chỉ bật tài khoản mô phỏng trong Development, yêu cầu cấu hình đích theo chi nhánh, BIN thử nghiệm và kiểm tra quyền sở hữu D-17b. Khi chọn chuyển khoản, giao dịch kiểm lại tài khoản nhận và grace cùng giá/chính sách dưới khóa cấu hình và Branch. Nếu khác điều khoản đã gửi thì yêu cầu xác nhận lại. Kết quả lấy snapshot bất biến và tiền đã ghi trong sổ. QR tạo bằng `PngByteQRCode` offline, kiểm tra lại chủ đơn, phiên và `now <= D && now < H` mỗi lần tải. Trang này chỉ đọc dữ liệu thanh toán.

### 18.6. Interface và webhook
Application IBankTransferProvider/normalized notification không phụ thuộc HttpRequest; Web truyền body/headers abstract hoặc adapter Infrastructure xác thực qua normalized request contract. HTTPS only, 64KB/rate limit, auth constant time/key rotation, no cookie/CSRF, sai auth 401, parse 400, too large 413. Parse timestamp offset/timezone verified. Lưu toàn bộ notification hợp lệ (kể cả tiền ra hoặc đã xác định ngoài AeroZone thành Ignored; định danh mơ hồ giữ chưa giải quyết), unique/hash, commit inbox rồi trả exact success contract. Lỗi inbox 5xx. Không redirect HTTP, không fire-and-forget. Recovery worker dùng durable inbox.
### 18.7. Reconciliation
R4 + DB §5: worker mỗi 1s xử lý Received, recheck under lock branch/customer/booking/bank, TransactionTime<=D và now<H; credit cap Final-PaidAmount, status Matched/Partial/Excess; NeedsReview/Unmatched/LateOrInvalid không tự hạch toán. Duplicate không overwrite; conflict hash cảnh báo. Excess/late refund ngoài ledger; manual assign chỉ đúng branch/account/Pending/hạn; manual match chỉ khi thỏa toàn bộ điều kiện D-17b về tiền vào, đường hạch toán, amount/reference/BIN/account và branch. Nếu danh tính tài khoản mơ hồ, giữ chưa giải quyết và không credit. Khi khớp chỉ gán ManualPaymentId, AppliedAmount và audit; không ghi Payment, PaidAmount hay điểm lần hai; không dismiss incoming chưa xử lý. Audit và notify sau commit. Retry với fresh context.
### 18.8. Trang thanh toán
Poll 3s khi tab visible, refresh khi resume, dừng Confirmed/terminal; khi hết D không QR, hiển thị đang đối soát đến H; sau H hiển thị hết hạn và không cho gửi cọc. UI update <=5s, confirm p95 <=10s từ webhook cần đo thật.
### 18.9. Tác vụ nền
Received worker mỗi 1s + startup recovery, optional provider API periodic <=5 phút nếu hỗ trợ. BookingMaintenanceWorker riêng, cạnh tranh cùng lock; partial hết H giải phóng sân và hoàn đã thu. Không hồi sinh đơn.
### 18.10. Đối soát UI
Manager/Admin theo R3, Admin xử lý branch null; list/filter trạng thái, ngày, branch, reference; mask content; assign/match/refund request/approve/settle theo R2/R4. Không hiển thị full payload hoặc secrets. Tài khoản nhận config chặn khi còn mở.
### 18.11. Threat model
Forged webhook -> auth/HTTPS; replay -> unique/hash; IDOR -> owner/scope; wrong account/multiple ref -> unmatched/ignored; race -> shared lock protocol; browser tamper -> server authoritative; leaked secrets -> rotation/redaction; callback outage -> durable inbox/reconciliation; late money -> manual refund, no revive.
### 18.12. Vận hành
Secrets env/User Secrets, fake mặc định, staging cô lập, real endpoint chỉ khi contract và gate được duyệt; audit queue age và cảnh báo >30 phút, xử lý ngày vận hành kế tiếp. Không public .NET 8 production.
### 18.13. Kiểm thử
BR-24 decision table, 20 replay, conflicting payload, wrong auth/account/PayRef, outgoing, partial+excess, expired boundaries D/H, worker race, recovery after inbox commit, manual match đúng một lần; từ chối gán khi thiếu BIN/tham chiếu, sai tài khoản hoặc lệch scope; không credit tự động khi định danh mơ hồ; refund outside ledger, customer polling, QR vectors. UAT-15..21/26/30; UAT-21 conditional provider API, fake test và real gate riêng.

## 19. Cross-document gate v2.3
DATABASE_DESIGN v2.3 là hợp đồng 19 bảng. DECISIONS R1–R7, D-17a/D-17b và D-20–D-22 là quy tắc bắt buộc. AZ-003.5 giao tài liệu, mapping và metadata offline; AZ-004 tạo migration và seed sau review. Các ví dụ UI/API trong SDS mô tả thiết kế cho milestone tương ứng.
