# AeroZone — Database Design v2.1

Baseline đề xuất, 29/11/2026. SQL Server 2022, EF Core Code First. Chỉ tạo migration sau duyệt DECISIONS. Schema này là nguồn vật lý mục tiêu, thay các DDL minh họa cũ trong SDS.

## 1. Quy ước
- PK Id int identity trừ AuditLogs, BankTransactions (bigint), SystemSettings (Key), BookingCodeSequences (BookingDate). FK đúng kiểu PK, ON DELETE NO ACTION. NOT NULL trừ dấu `?`. Chuỗi Unicode nvarchar với độ dài hữu hạn; mã kỹ thuật varchar. Enum string có CHECK. Tiền decimal(18,0), tỷ lệ decimal(5,2), timestamp datetime2(0) giờ Việt Nam theo IClock, ngày date. RowVersion SQL rowversion. Không dùng default SYSDATETIME theo timezone máy chủ.
- Unique tên đăng nhập không phân biệt hoa thường, normalize username lowercase và SĐT về dạng chuẩn Việt Nam trước ghi; giữ unique kể cả xóa mềm. Không lưu mật khẩu thô.
- Mỗi thay đổi schema qua migration; DB app production không có DDL và không DELETE bảng nghiệp vụ; migration bằng tài khoản riêng. Bảo vệ DataProtection keys bằng cơ chế mã hóa phù hợp môi trường.

## 2. Danh mục 17 bảng
Các trường cơ bản kế thừa SDS 5.1; danh sách sau là hợp đồng schema. `?` nullable.

| Bảng | Cột (ngoài Id) | Ràng buộc/index |
|---|---|---|
| Branches | Name(100), Address(250), Phone(20), IsActive, CreatedAt, BankName?(50), BankBin?(6), BankAccountNumber?(30), BankAccountName?(100) | UQ Name; toàn bộ Bank* null hoặc đều có; filtered UQ BankAccountNumber (định danh account duy nhất trong v1.0) |
| Courts | BranchId FK, Name(80), CourtType(20), IsActive | UQ BranchId+Name; enum Standard/VIP |
| Users | BranchId? FK, Username(30), PasswordHash(100), FullName(100), Role(20), IsActive, FailedLoginCount, LockoutEnd?, LastLoginAt?, MustChangePassword, SecurityStamp(64), CreatedAt, RowVersion | UQ Username; Manager/Staff có branch, Admin/Customer null; FailedLoginCount>=0 |
| MembershipTiers | Name(50), MinPoints, DiscountPercent, Description?(250) | UQ Name, MinPoints; >=0, discount 0..100; service bảo vệ hạng gốc và thứ tự discount |
| Customers | UserId? FK, MembershipTierId FK, FullName(100), PhoneNumber(20), Email?(254), TotalPoints, IsActive, RowVersion | UQ PhoneNumber; filtered UQ UserId; TotalPoints>=0 |
| PriceRules | DayType(20), StartMinute, EndMinute, PricePerHour, IsActive | CHECK 360<=start<end<=1440, mốc chia hết 30, giá>=0; IX DayType/StartMinute; service kiểm coverage |
| FixedSchedules | CourtId FK, CustomerId FK, DayOfWeek, StartTime, EndTime, StartDate, EndDate, IsActive, CreatedByUserId FK, IdempotencyKey(64), RequestHash(64) | time lưu phút hoặc TimeSpan mapping rõ 24:00 (ưu tiên phút); day 0..6; UQ CreatedByUserId+IdempotencyKey; IX CourtId/DayOfWeek active |
| Bookings | BookingCode(20), CourtId FK, CustomerId FK, FixedScheduleId? FK, StartTime, EndTime, OriginalAmount, DiscountPercent, FinalAmount, DepositAmount, PaidAmount, Status(20), BookingType(20), Channel(20), PayRef?(10), CreatedAt, CreatedByUserId? FK, UpdatedAt?, CancelledAt?, CancelReason?(200), Notes?(500), DepositDeadlineAt?, HoldExpiresAt?, CheckedInAt?, CompletedAt?, CreateRequestKey?(64), RequestHash?(64), RowVersion | UQ BookingCode; filtered UQ PayRef; filtered UQ CreatedByUserId+CreateRequestKey; filtered UQ FixedScheduleId+StartTime; IX CourtId/StartTime INCLUDE EndTime/Status; IX CustomerId/Status; IX Status/HoldExpiresAt; CHECK End>Start, amounts nonnegative, deposit<=final; paid may exceed repriced final pending refund |
| BookingPriceDetails | BookingId FK, StartTime, EndTime, PricePerHour, Amount | UQ BookingId+StartTime; 30-min block; price>=0; Amount decimal(18,1) to preserve half-VND before final rounding; OriginalAmount rounded once; audit old/new snapshot on reschedule |
| Payments | BookingId FK, Amount, PaymentMethod(20), PaymentType(20), PaymentTime, Notes?(500), CreatedByUserId? FK, IdempotencyKey?(128), RequestHash?(64), ReferenceCode?(100), BankTransactionId? FK | Amount>0; IX BookingId, PaymentTime; filtered UQ IdempotencyKey, BankTransactionId; append-only |
| BankTransactions | Provider(30), ProviderTxnId(100), ReferenceCode?(100), AccountNumber(30), Amount, Content?(500), TransactionTime, ReceivedAt, ProcessedAt?, Status(20), BranchId? FK, BookingId? FK, ResolvedByUserId? FK, ResolutionNote?(500), RawJson?, AppliedAmount, RefundedAmount, RowVersion | UQ Provider+ProviderTxnId; IX Status/ReceivedAt, BookingId; Amount>0; AppliedAmount+RefundedAmount<=Amount (RefundedAmount chỉ phần chưa hạch toán); Payment link inverse qua Payments.BankTransactionId, không FK vòng |
| RefundRequests | BookingId? FK, BankTransactionId? FK, Amount, Reason(250), Status(20), RequestedAt, RequestedByUserId? FK, ResolvedAt?, ResolvedByUserId? FK, PaymentId? FK, ReferenceCode?(100), IdempotencyKey(128), RowVersion | ít nhất 1 FK nguồn; Amount>0; UQ IdempotencyKey; filtered UQ PaymentId; trạng thái Pending/Approved/Completed/Rejected; nguồn Booking là đã hạch toán, chỉ BankTransaction là chưa hạch toán |
| PointTransactions | CustomerId FK, BookingId? FK, Points, Reason(250), CreatedAt, AdjustmentKey?(128) | IX CustomerId/CreatedAt; filtered UQ BookingId khi Points>0; filtered UQ AdjustmentKey; Points !=0 |
| SystemSettings | Key(80) PK, Value(200), Description(250) | validate theo whitelist và kiểu |
| AuditLogs | UserId? FK, Username(30), Action(80), EntityType(80), EntityId(80), OldValues?, NewValues?, IpAddress?(45), CorrelationId(64), CreatedAt | IX CreatedAt, EntityType/EntityId, UserId/CreatedAt; redact secrets; retention policy |
| DataProtectionKeys | FriendlyName?, Xml? | EF DataProtection integration; encrypt at rest |
| BookingCodeSequences | BookingDate PK, LastSequence | CHECK LastSequence>=0; update atomic theo ngày; D3 minimum width, không giới hạn 999 |

## 3. ERD logic
```mermaid
erDiagram
    Branches ||--o{ Courts : owns
    Branches o|--o{ Users : scopes
    Users o|--o| Customers : links
    MembershipTiers ||--o{ Customers : ranks
    Courts ||--o{ Bookings : hosts
    Customers ||--o{ Bookings : reserves
    Courts ||--o{ FixedSchedules : hosts
    Customers ||--o{ FixedSchedules : reserves
    FixedSchedules o|--o{ Bookings : generates
    Bookings ||--o{ BookingPriceDetails : snapshots
    Bookings ||--o{ Payments : ledger
    Bookings o|--o{ PointTransactions : awards
    Customers ||--o{ PointTransactions : owns
    Branches o|--o{ BankTransactions : receives
    Bookings o|--o{ BankTransactions : matches
    BankTransactions o|--o| Payments : credits
    Bookings o|--o{ RefundRequests : requests
    BankTransactions o|--o{ RefundRequests : requests
    Payments o|--o| RefundRequests : settles
```

## 4. Invariants và transaction
- Overlap: start < existing.End && existing.Start < end, cùng sân, không Cancelled. Gap 30 phút xét ngày chơi, 06:00–24:00; hủy không bị cấm vì gap.
- Create, reschedule, fixed schedule: Serializable; khóa theo SDS 9.3, đọc lại customer/branch/court/price/status. Cùng khách tối đa 3 Online Pending. Unique không thay thế kiểm overlap. Mọi retry dùng context mới; request idempotency scoped actor+operation+hash.
- PaidAmount = sum Deposit/Final - sum Refund; RefundRequest chưa thực trả không tham gia ledger. Không ghi Payment 0. Cọc zero tự Confirmed; đủ tiền cho CheckedIn thì Complete không cần thêm khoản thu. Điều chỉnh sau Completed không tự chuyển trạng thái; điểm điều chỉnh theo tiền ròng, báo cáo hiển thị điều chỉnh.
- Refund: số đang yêu cầu + đã hoàn không vượt số có thể hoàn; cùng transaction khóa nguồn, kiểm trạng thái; xác nhận đúng một lần sau thực trả. Tiền chưa hạch toán không ghi Refund Payment.
- Bank: lưu inbox trước, khóa/kiểm lại status khi xử lý; 1 provider transaction tối đa 1 Payment; phần chưa ghi nhận theo dõi riêng. Không để tiền thật quyết định bởi browser.
- Price snapshot được lưu cùng booking; thay giá không đổi đơn cũ. Reschedule lưu snapshot mới và audit bản cũ. Nếu cần hóa đơn bất biến từng lần in, bổ sung phiên bản hóa ở release sau.
- Thời điểm đóng cửa 24:00 biểu diễn 00:00 hôm sau; không dùng TimeOnly cho 1440. Kiểm DB + service cho mốc 30 phút.

## 5. Seed và cấu hình
3 chi nhánh Cầu Giấy/Đống Đa/Thanh Xuân, mỗi nơi 6 sân; 11 tài khoản như Overview, 3 tier Đồng 0/0%, Bạc 500/5%, Vàng 1500/10%; khách lẻ riêng không cộng điểm. Giá seed phải phủ kín hai loại ngày theo ví dụ SRS; khung thiếu cần xác nhận, không tự coi giá ví dụ là giá kinh doanh. Seed điểm lịch sử hoặc opening balance để TotalPoints đối soát được.

| Key | Default |
|---|---:|
| DepositPercent | 30 |
| MinDurationMinutes | 60 |
| MaxDurationMinutes | 240 |
| DepositDeadlineHours | 2 |
| FreeCancelHours | 24 |
| NoShowGraceMinutes | 30 |
| MaxPendingPerCustomer | 3 |
| LoginMaxAttempts | 5 |
| LoginLockoutMinutes | 15 |
| BankTransferGraceMinutes | 10 |
| MinOnlineLeadMinutes | 30 |

MinDuration cố định 60 để giữ Gap Rule; các giá trị khác validate kiểu, giới hạn hợp lý, không hồi tố deadline của đơn đã tạo. Production chỉ seed dữ liệu cấu hình và admin mạnh từ secret, không demo accounts.

## 6. Migration và kiểm chứng
Tạo entities + configurations + AppDbContext + design-time factory nếu cần. Ghim EF/SDK bằng manifest/central packages. `dotnet ef migrations add InitialCreate --project src/AeroZone.Infrastructure --startup-project src/AeroZone.Web --output-dir Persistence/Migrations`; review SQL idempotent trước `database update`. Không xóa DB ngoài môi trường test được xác nhận. Test migration trên SQL Server thật, seed hai lần, constraint, concurrent booking, webhook replay, refund, restore. Chưa có DDL thực thi hoặc migration đã chạy trong bộ tài liệu này.
