# AeroZone — Database Design v2.2.1

Hợp đồng vật lý mục tiêu cho AZ-003, SQL Server 2022 + EF Core Code First, 17 bảng. Hợp đồng v2.2.1 gồm D-17a/D-17b được chủ dự án phê duyệt ngày 30/11/2026 theo nguồn xác nhận tại DECISIONS.md. Chưa có entity/migration/SQL chạy thực tế. DECISIONS R1–R5 là quy tắc nghiệp vụ chi tiết, SRS là yêu cầu, SDS là thiết kế dịch vụ. Không thêm bảng ngoài danh mục mà không ghi quyết định mới.

## 1. Quy ước kiểu dữ liệu

- Mỗi bảng có Id `int IDENTITY` PK, trừ BankTransactions/AuditLogs Id `bigint IDENTITY`, SystemSettings Key PK và BookingCodeSequences BookingDate PK. Tất cả FK đúng kiểu PK, `ON DELETE NO ACTION`; không cascade xóa nghiệp vụ. `?` là nullable, còn lại NOT NULL. `str(n)` = nvarchar(n), `code(n)` = varchar(n), `text` = nvarchar(max) có giới hạn payload ở service. `bool` = bit, `int` = int, `long` = bigint, `money` = decimal(18,0) không phải kiểu SQL money, `pct` = decimal(5,2), `blockmoney` = decimal(18,1), `dt` = datetime2(0) local UTC+7, `date` = date, `rv` = rowversion, `enum(n)` = varchar(n) + CHECK. SQL không mặc định SYSDATETIME/GETDATE/GETUTCDATE; timestamp cấp từ IClock. 24:00 là 00:00 hôm sau; khung cố định dùng phút nguyên, không dùng TimeOnly cho 1440.
- Username normalize lowercase, trim; unique collation không phân biệt hoa thường (ví dụ Latin1_General_100_CI_AS cho Username), mã kỹ thuật normalize ASCII/case theo hợp đồng. Phone chuẩn 10 chữ số dạng 0xxxxxxxxx; duy nhất khi khác NULL, giữ cả soft-delete. Decimal tiền VND giới hạn giá mỗi giờ 0..100.000.000; Amount thu/hoàn >0; không dùng float. Chuỗi được validate độ dài ở server, không cắt âm thầm. Không lưu mật khẩu thô.
- Đặt tên bảng như danh mục (ToTable), PK_/FK_/UX_/IX_/CK_ có tên tường minh; index filtered sử dụng cú pháp SQL Server. RowVersion IsRowVersion/IsConcurrencyToken. Idempotency receipt trong AuditLogs là nguồn duy nhất cho mutation API (không phải key global tùy ý); unique ProviderTxnId và Award là bảo vệ chuyên biệt. Xem §5.

## 2. Danh mục vật lý

### 01 Branches
`Id`, `Name str(100)`, `Address str(250)`, `Phone code(20)`, `IsActive bool`, `CreatedAt dt`, `BankName? str(50)`, `BankBin? code(6)`, `BankAccountNumber? code(30)`, `BankAccountName? str(100)`, `RowVersion rv`.
- UQ(Name); filtered UQ(BankBin,BankAccountNumber) WHERE BankBin IS NOT NULL AND BankAccountNumber IS NOT NULL; Bank* cùng NULL hoặc cùng NOT NULL. BIN đúng 6 chữ số ASCII; số tài khoản chuẩn hóa theo D-17b. Kiểm cấu hình hiện tại, audit và snapshot lịch sử trên Bookings/Payments thuộc chi nhánh để cấm tái sử dụng cùng cặp BIN/số tài khoản sang branch khác. Audit lifecycle khi tạo, kích hoạt/vô hiệu. Không đổi Bank* khi đơn/giao dịch còn mở (R3).

### 02 Courts
`Id`, `BranchId int FK Branches`, `Name str(80)`, `CourtType enum(20)`, `IsActive bool`, `CreatedAt dt`, `RowVersion rv`.
- UQ(BranchId,Name); CHECK CourtType; IX(BranchId,IsActive). Branch bất biến sau tạo để báo cáo lịch sử đúng; deactivate theo R3, audit lifecycle. Không hard-delete.

### 03 Users
`Id`, `BranchId? int FK Branches`, `Username code(30)`, `PasswordHash str(100)`, `FullName str(100)`, `Role enum(20)`, `IsActive bool`, `FailedLoginCount int`, `LockoutEnd? dt`, `LastLoginAt? dt`, `MustChangePassword bool`, `SecurityStamp code(64)`, `CreatedAt dt`, `RowVersion rv`.
- UQ(Username); CHECK Role; Manager/Staff BranchId NOT NULL, Admin/Customer NULL; FailedLoginCount>=0. IX(BranchId,Role,IsActive). Không lưu password/token thô.

### 04 MembershipTiers
`Id`, `Name str(50)`, `MinPoints int`, `DiscountPercent pct`, `Description? str(250)`, `RowVersion rv`.
- UQ(Name), UQ(MinPoints); MinPoints>=0, discount 0..100. Service đảm bảo hạng gốc 0, discount không giảm theo thứ tự, không xóa tier đã tham chiếu hoặc hạng gốc.

### 05 Customers
`Id`, `UserId? int FK Users`, `MembershipTierId int FK MembershipTiers`, `OriginBranchId? int FK Branches`, `CreatedByUserId? int FK Users`, `FullName str(100)`, `PhoneNumber? code(20)`, `Email? str(254)`, `TotalPoints int`, `IsActive bool`, `IsWalkIn bool`, `CreatedAt dt`, `RowVersion rv`.
- Filtered UQ(PhoneNumber) WHERE PhoneNumber IS NOT NULL; filtered UQ(UserId) WHERE UserId IS NOT NULL; filtered UQ(IsWalkIn) WHERE IsWalkIn=1. CHECK TotalPoints>=0; IsWalkIn=1 yêu cầu PhoneNumber/UserId/OriginBranchId NULL, TotalPoints=0 và IsActive=1; IsWalkIn=0 yêu cầu PhoneNumber NOT NULL. Tier gốc và User.Role=Customer khi liên kết do service kiểm. IX(OriginBranchId,IsActive), IX(FullName); phạm vi hồ sơ theo R3, không xóa cứng.

### 06 PriceRules
`Id`, `DayType enum(20)`, `StartMinute int`, `EndMinute int`, `PricePerHour money`, `IsActive bool`.
- CHECK 360<=StartMinute<EndMinute<=1440, hai mốc chia hết 30, price 0..100000000. IX(DayType,IsActive,StartMinute); filtered UQ(DayType,StartMinute) WHERE IsActive=1. Coverage contiguous cả hai loại ngày bằng transaction service; thay bộ giá bằng deactive cũ + thêm mới, audit. Không xóa lịch sử.

### 07 FixedSchedules
`Id`, `CourtId int FK Courts`, `CustomerId int FK Customers`, `DayOfWeek int`, `StartMinute int`, `EndMinute int`, `StartDate date`, `EndDate date`, `IsActive bool`, `CreatedByUserId int FK Users`, `CreatedAt dt`, `RowVersion rv`.
- DayOfWeek 0=Sunday..6=Saturday; StartDate<=EndDate, mốc 360..1440/bội 30, duration 60..1080; EndDate = StartDate + 21 ngày khi tạo lần đầu (service); StartDate là ngày occurrence đầu, đúng thứ. IX(CourtId,DayOfWeek,IsActive), IX(CustomerId). Không đổi từng booking Fixed. Hủy/gia hạn dùng receipt chung, unique occurrence ở Bookings.

### 08 Bookings
`Id`, `BookingCode code(20)`, `CourtId int FK Courts`, `CustomerId int FK Customers`, `FixedScheduleId? int FK FixedSchedules`, `StartTime dt`, `EndTime dt`, `OriginalAmount money`, `DiscountPercent pct`, `FinalAmount money`, `DepositAmount money`, `PaidAmount money`, `DepositPercentSnapshot pct`, `DepositDeadlineHoursSnapshot int`, `FreeCancelHoursSnapshot int`, `NoShowGraceMinutesSnapshot int`, `BankTransferGraceMinutesSnapshot int`, `Status enum(20)`, `BookingType enum(20)`, `Channel enum(20)`, `PayRef? code(10)`, `BankBinSnapshot? code(6)`, `BankAccountNumberSnapshot? code(30)`, `BankAccountNameSnapshot? str(100)`, `BankNameSnapshot? str(50)`, `CreatedAt dt`, `CreatedByUserId? int FK Users`, `UpdatedAt? dt`, `CancelledAt? dt`, `CancelReason? str(250)`, `Notes? str(500)`, `PriceRevision int`, `DepositDeadlineAt? dt`, `HoldExpiresAt? dt`, `CheckedInAt? dt`, `CompletedAt? dt`, `RowVersion rv`.
- UQ(BookingCode), filtered UQ(PayRef) WHERE PayRef IS NOT NULL, filtered UQ(FixedScheduleId,StartTime) WHERE FixedScheduleId IS NOT NULL. IX(CourtId,StartTime) INCLUDE(EndTime,Status); IX(CustomerId,Status,Channel); IX(CustomerId,StartTime); IX(Status,HoldExpiresAt); IX(Status,StartTime); IX(BankBinSnapshot,BankAccountNumberSnapshot) WHERE BankBinSnapshot IS NOT NULL AND BankAccountNumberSnapshot IS NOT NULL.
- CHECK PriceRevision>=1, End>Start, giây=0, minute IN(0,30), Start>=06:00, End<=00:00 hôm sau, duration 60..1080; Original/Final/Paid>=0, Final<=Original, 0<=Deposit<=Final, discount/deposit percent 0..100, các snapshot setting theo §6 (DepositPercentSnapshot, DepositDeadlineHoursSnapshot, FreeCancelHoursSnapshot, NoShowGraceMinutesSnapshot, BankTransferGraceMinutesSnapshot); không CHECK Paid<=Final vì đổi lịch/hoàn mở. FixedScheduleId NOT NULL iff BookingType=Fixed; WalkIn Channel=Counter, DepositAmount=0; Fixed Channel=System; Single Channel=Counter hoặc Online. PayRef NOT NULL chỉ Online, dài 10 bắt đầu AZ và alphabet R4 (kiểm app + SQL khả thi). PayRef và bốn cột Bank*Snapshot cùng NULL hoặc cùng có; BIN/số tài khoản hợp lệ theo quy ước D-17b. D/H cả hai null hoặc cả hai có, chỉ Online; CreatedAt<=D<=H<=Start tại thời điểm tạo/đổi; Online Pending bắt buộc D/H; giữ D/H lịch sử sau Confirmed/Cancelled nếu có, trừ reschedule đã đủ cọc thì null và audit giá trị cũ. Cancelled yêu cầu CancelledAt/reason; CheckedIn/Completed yêu cầu CheckedInAt; Completed yêu cầu CompletedAt; các timestamp không trước CreatedAt; service kiểm state machine. Creator null chỉ system. Overlap/gap/limit và quyền là transaction/service (không thể chỉ CHECK). CourtId có thể đổi trong cùng branch khi reschedule; branch được suy ra từ Court bất biến.

### 09 BookingPriceDetails
`Id`, `BookingId int FK Bookings`, `StartTime dt`, `EndTime dt`, `PricePerHour money`, `Amount blockmoney`, `Revision int`, `IsCurrent bool`.
- UQ(BookingId,Revision,StartTime), filtered UQ(BookingId,StartTime) WHERE IsCurrent=1; CHECK Revision>=1, duration=30 phút, aligned, price 0..100000000, Amount=PricePerHour/2 (decimal). Service kiểm current revision = Booking.PriceRevision, block contiguous phủ toàn bộ booking và Round(sum Amount)=Original. Append-only revision khi reschedule: deactive revision cũ, thêm revision mới trong cùng transaction; audit snapshot cũ/mới; không DELETE. Hóa đơn hiện hành lấy revision hiện hành, lịch sử giữ nguyên.

### 10 Payments
`Id`, `BookingId int FK Bookings`, `Amount money`, `PaymentMethod enum(20)`, `PaymentType enum(20)`, `PaymentTime dt`, `BankBinSnapshot? code(6)`, `BankAccountNumberSnapshot? code(30)`, `Notes? str(500)`, `CreatedByUserId? int FK Users`, `ReferenceCode? code(100)`, `BankTransactionId? long FK BankTransactions`.
- CHECK account snapshot theo D-17b: Cash yêu cầu cả hai cột NULL; BankTransfer yêu cầu cả hai NOT NULL, BIN đúng 6 byte ASCII [0-9] và số tài khoản có nội dung không rỗng sau khi bỏ khoảng trắng hai đầu. Mỗi nhánh CHECK phải có IS NULL/IS NOT NULL tường minh để SQL UNKNOWN không cho qua giá trị NULL sai trạng thái. Có thể kiểm BIN bằng DATALENGTH=6 và NOT LIKE '%[^0-9]%' với binary collation. Service xác minh chuẩn/định danh số tài khoản theo provider/account contract. Snapshot bất biến: tài khoản AeroZone nhận cho Deposit/Final, gửi cho Refund.
- Amount>0; enum CHECK; BankTransactionId chỉ cho Deposit/BankTransfer do webhook, filtered UQ(BankTransactionId) WHERE BankTransactionId IS NOT NULL; IX(BookingId,PaymentTime), IX(PaymentTime) INCLUDE(BookingId,Amount,PaymentType); refund ReferenceCode bắt buộc. Append-only không UPDATE/DELETE; receipt ở AuditLogs. PaymentTime là lúc tiền thực thu/thực hoàn (bank event time nếu webhook; manual ghi thời điểm thực trả/thu, không future), audit CreatedAt lúc ghi sổ. Manual backdate chỉ Manager/Admin có chứng từ; Staff ghi thời điểm hiện tại. Không sinh Payment 0; net ledger và cap kiểm service.

### 11 BankTransactions
`Id bigint`, `Provider code(30)`, `ProviderTxnId code(100)`, `ReferenceCode? code(100)`, `BankBin? code(6)`, `AccountNumber code(30)`, `Amount money`, `IsIncoming bool`, `Content? str(500)`, `PayloadHash code(64)`, `TransactionTime dt`, `ReceivedAt dt`, `ProcessedAt? dt`, `Status enum(20)`, `BranchId? int FK Branches`, `BookingId? int FK Bookings`, `ResolvedByUserId? int FK Users`, `ResolutionNote? str(500)`, `AppliedAmount money`, `RefundedAmount money`, `ManualPaymentId? int FK Payments`, `RowVersion rv`.
- UQ(Provider,ProviderTxnId); filtered UQ(ManualPaymentId) WHERE ManualPaymentId IS NOT NULL; IX(Status,ReceivedAt), IX(BookingId), IX(BranchId,Status,ReceivedAt), IX(BankBin,AccountNumber,TransactionTime). BankBin NULL khi chưa xác minh được, nếu có phải đúng 6 chữ số ASCII. Amount>0, Applied/Refunded>=0, Applied+Refunded<=Amount; tiền ra Applied/Refunded=0. ManualPaymentId phải theo toàn bộ điều kiện D-17b: incoming, Payment thu tay Deposit/Final BankTransfer với BankTransactionId NULL, exact amount/reference/BIN/account, cùng branch được phép và hai phía không có đường hạch toán xung đột. AppliedAmount ghi khoản đã nhận diện trong ledger; không ghi Payment, PaidAmount hay điểm lần hai. Quan hệ hai chiều khác nghĩa với Payments.BankTransactionId, NO ACTION; insert inbox trước, Payment webhook không có ManualPaymentId; service cấm dùng cả hai đường cho cùng transaction hoặc dùng Payment webhook làm manual match. Không lưu RawJson; lưu hash payload canonical và dữ liệu đã parse, nội dung giới hạn/che khi hiển thị. Status theo R4; duplicate không đổi status.

### 12 RefundRequests
`Id`, `BookingId? int FK Bookings`, `BankTransactionId? long FK BankTransactions`, `Amount money`, `Reason str(250)`, `Status enum(20)`, `RequestedAt dt`, `RequestedByUserId? int FK Users`, `ApprovedAt? dt`, `ApprovedByUserId? int FK Users`, `ResolvedAt? dt`, `ResolvedByUserId? int FK Users`, `ResolutionNote? str(500)`, `PaymentId? int FK Payments`, `RefundMethod? enum(20)`, `ReferenceCode? code(100)`, `SettledAt? dt`, `RowVersion rv`.
- XOR BookingId/BankTransactionId; amount>0; filtered UQ(PaymentId) WHERE PaymentId IS NOT NULL; filtered UQ(BookingId,ReferenceCode) WHERE BookingId IS NOT NULL AND ReferenceCode IS NOT NULL; tương tự UQ(BankTransactionId,ReferenceCode) cho ngoài ledger. IX(BookingId,Status), IX(BankTransactionId,Status), IX(Status,RequestedAt). Pending không có approval/resolve/payment; Approved có ApprovedAt/By, không settlement; Completed có approval + ResolvedAt/By + SettledAt + method + reference; Completed booking có PaymentId, Completed bank không PaymentId. Rejected có ResolvedAt/By + lý do, không PaymentId/settlement; approval có thể có nếu reject sau approve. Service kiểm liên kết Payment Refund cùng booking/amount/method/time/reference và giới hạn nghĩa vụ theo R2. Không xóa request; retry qua receipt. Không hoàn tiền tài khoản không thuộc AeroZone hoặc tiền ra (Ignored chỉ ghi nhận/kiểm tra, không tự refund).

### 13 PointTransactions
`Id`, `CustomerId int FK Customers`, `BookingId? int FK Bookings`, `Kind enum(20)`, `Points int`, `Reason str(250)`, `CreatedAt dt`, `CreatedByUserId? int FK Users`, `AdjustmentKey code(128)`.
- UQ(AdjustmentKey), filtered UQ(BookingId) WHERE Kind='Award' AND BookingId IS NOT NULL; IX(CustomerId,CreatedAt), IX(BookingId). CHECK Points<>0; Award >0 và BookingId có; Adjustment BookingId có, delta bất kỳ khác 0; Opening >0 và BookingId NULL; Manual BookingId NULL. Filtered UQ(CustomerId) WHERE Kind='Opening'. Append-only. Service khóa customer, kiểm customer của booking, không điểm khách lẻ, tính delta/total theo R2. Key deterministic cho Award/Opening và operation receipt ID hoặc PaymentId cho điều chỉnh, manual unique scope; không cộng lại khi replay.

### 14 SystemSettings
`Key code(80) PK`, `Value str(200)`, `Description str(250)`, `RowVersion rv`.
- Key whitelist 11 khóa, type và domain theo §6; validate toàn bộ trước commit, audit. Không sửa MinDurationMinutes.

### 15 AuditLogs
`Id bigint`, `UserId? int FK Users`, `Username str(30)`, `ActorRole code(20)`, `ActorBranchId? int FK Branches`, `Action code(80)`, `EntityType code(80)`, `EntityId? code(80)`, `Outcome enum(20)`, `OldValues? text`, `NewValues? text`, `IpAddress? code(45)`, `CorrelationId code(64)`, `CreatedAt dt`, `ActorKey? code(80)`, `Operation? code(80)`, `RequestKey? code(64)`, `RequestHash? code(64)`, `ResultJson? text`.
- IX(CreatedAt), IX(EntityType,EntityId,CreatedAt), IX(UserId,CreatedAt); filtered UQ(ActorKey,Operation,RequestKey) WHERE RequestKey IS NOT NULL. 5 receipt fields đều có hoặc đều null; receipt chỉ Outcome=Succeeded. ActorRole Admin/Manager/Staff/Customer/System/Guest; Outcome Succeeded/Denied/Failed. ActorBranchId snapshot; không FK role. Audit immutable; preserve lifecycle/receipt theo R5; không đưa PII vào ResultJson. Giới hạn ResultJson chỉ dữ liệu ID/kết quả an toàn, tối đa 64KB. Receipt không cần ghi riêng bảng thứ 18; một audit chính nhận metadata, các audit phụ không có receipt. Nếu payload lớn lưu hash, không lưu raw request.

### 16 DataProtectionKeys
`Id`, `FriendlyName? str(200)`, `Xml? text` (EF Data Protection). Map tường minh entity Microsoft DataProtectionKey qua IDataProtectionKeyContext trên AppDbContext duy nhất trong Infrastructure (D-17a). AZ-003 kiểm mapping/interface offline. Khi kích hoạt sau, cấu hình và kiểm chứng mã hóa khóa at rest riêng; lưu DB không tự mã hóa. Không seed khóa dùng chung, app account chỉ có quyền cần thiết.

### 17 BookingCodeSequences
`BookingDate date PK`, `LastSequence int`.
- CHECK 1<=LastSequence<=999999999 (row chưa cấp số chưa tồn tại). Atomic insert/update trong transaction; khóa sequence theo ngày chơi lúc tạo; D3 minimum width, 1000 không tràn format; code tối đa 20 ký tự (seq tối đa 999.999.999). Khi vượt 999.999.999 thì báo lỗi vận hành, không reset sequence. Không xóa sequence khi cancel.

## 3. Enum chuẩn

| Enum | Giá trị |
|---|---|
| Role | Admin, Manager, Staff, Customer |
| CourtType | Standard, VIP |
| BookingStatus | Pending, Confirmed, CheckedIn, Completed, Cancelled, NoShow |
| BookingType | Single, Fixed, WalkIn |
| BookingChannel | Counter, Online, System |
| DayType | Weekday, Weekend |
| PaymentMethod | Cash, BankTransfer |
| PaymentType | Deposit, Final, Refund |
| BankTxnStatus | Received, Matched, Partial, Excess, NeedsReview, LateOrInvalid, Unmatched, Ignored, Resolved |
| RefundStatus | Pending, Approved, Completed, Rejected |
| PointTransactionKind | Opening, Award, Adjustment, Manual |
| AuditOutcome | Succeeded, Denied, Failed |

Duplicate là kết quả xử lý webhook, không là BankTxnStatus. String enum conversion, max length 20, CHECK tường minh mọi enum, không nhận giá trị số/enum undefined. ActorRole thêm Guest/System là snapshot audit, không mở rộng User.Role.

## 4. ERD logic

```mermaid
erDiagram
    Branches ||--o{ Courts : owns
    Branches o|--o{ Users : scopes
    Branches o|--o{ Customers : origin
    Users o|--o| Customers : account
    MembershipTiers ||--o{ Customers : tier
    Courts ||--o{ Bookings : hosts
    Customers ||--o{ Bookings : reserves
    Courts ||--o{ FixedSchedules : hosts
    Customers ||--o{ FixedSchedules : reserves
    FixedSchedules o|--o{ Bookings : generates
    Bookings ||--o{ BookingPriceDetails : snapshots
    Bookings ||--o{ Payments : ledger
    Customers ||--o{ PointTransactions : points
    Bookings o|--o{ PointTransactions : earns
    Branches o|--o{ BankTransactions : receives
    Bookings o|--o{ BankTransactions : matches
    BankTransactions o|--o| Payments : automatic_credit
    Payments o|--o| BankTransactions : manual_reconciliation
    Bookings o|--o{ RefundRequests : booked_source
    BankTransactions o|--o{ RefundRequests : unbooked_source
    Payments o|--o| RefundRequests : settles
```

ERD không liệt kê mọi actor FK và các bảng độc lập. Quan hệ đầy đủ theo §2. Hai source FK RefundRequests là XOR, không phải cả hai.

## 5. Transaction và idempotency

- Mọi mutation lịch/tiền/điểm/hoàn đi qua Application contract + Infrastructure transaction; controller không có DbContext. Tạo/đổi lịch/fixed và thay bộ giá dùng Serializable. Để tránh race giữa nhiều loại action, v1 chọn khóa transaction `sp_getapplock` Exclusive theo tài nguyên có prefix AeroZone và normalized key, timeout hữu hạn; kiểm mã trả về, lock owner Transaction, rollback/retry nếu timeout/deadlock. Không dựa vào process lock. Thứ tự toàn cục: configuration/settings/price/tier (khi cần lock), Branch (ID tăng dần), Customer (ID tăng dần), Court (ID tăng dần), FixedSchedule (ID tăng dần), Booking (ID tăng dần), BankTransaction (ID tăng dần), RefundRequest (ID tăng dần), BookingCodeSequence (date tăng dần). Idempotency receipt lấy trước hoặc unique cuối transaction, không lấy actor key sau các lock nghiệp vụ. Mọi đường ghi cùng tài nguyên dùng cùng giao thức; không acquire khóa cấp trước sau khi đã cấp sau. Có thể dùng shared lock cho config/branch read để giảm contention; đo NFR và tối ưu có bằng chứng. Phạm vi lock branch/court không đổi giữa mutation; lấy ID ứng viên ngoài transaction, re-read/validate lại sau lock, nếu quan hệ thay đổi retry từ đầu. Giá/tier/config đọc trong transaction, thay giá dùng lock config cùng loại. Fixed batch khóa resource theo sorted ID/date, không lấy sequence rồi quay lại court.
- Booking overlap kiểm Start < existing.End AND existing.Start < End, same court, Status != Cancelled, loại chính booking khi reschedule. Gap 30 phút theo R1. Unique index không thay thế overlap; lock customer trước kiểm Online Pending count. Tất cả đường tạo/cancel/reschedule/fixed/worker dùng cùng protocol. Sequence update atomic trong transaction. SQL retry tối đa 3 lần thử lại khi transient/deadlock, mỗi lần DbContext/transaction mới; không retry lỗi nghiệp vụ. Kiểm trạng thái/timestamp/rowversion dưới khóa. Tín hiệu chỉ sau commit. NFR concurrency test 50/1000 same slot, multi-court same customer, race webhook/worker/check-in/complete/refund; đo thực, không claim bằng InMemory.
- Idempotency: API mutation lịch/tiền/hoàn/điểm/fixed dùng client key ASCII 1..64, actorKey=`U:<UserId>` hoặc `SYS:<job>` ổn định (không username/role/client-supplied ID); operation constant (CreateBooking, RescheduleBooking, CancelBooking, CreateFixedSchedule, CancelFixedSchedule, ExtendFixedSchedule, RecordDeposit, CompleteBooking, AdjustPayment, RequestRefund, ApproveRefund, RejectRefund, SettleRefund, AdjustPoints, ReconcileBank...), RequestHash SHA-256 hex của canonical payload đã validate gồm target ID, số tiền, method, timestamp được client gửi, các input business có ý nghĩa; thứ tự properties ổn định, decimal/date invariant, không hash server now hay giá tính sau, không chứa token. Kiểm auth/owner/scope hiện tại trước lookup và replay, đối chiếu cùng actor/op/key/hash; key khác payload -> 409 IDEMPOTENCY_CONFLICT. Nếu cùng hash trả receipt IDs + result an toàn, không thực thi lần nữa, kiểm access hiện tại trên entity. Fixed result lưu created IDs + skipped day/error codes. Request key không tự sinh lại khi retry cùng thao tác. Receipt audit cùng transaction; unique collision rollback rồi đọc receipt với context mới và kiểm quyền/hash. Lỗi validation/rollback không ghi success receipt. Worker key deterministic theo booking/event; bank dùng inbox unique + Payment.BankTransactionId. Không trả nguyên JSON PII, không tiết lộ resource trái quyền.
- Finance: lock nguồn booking/bank và customer trước cập nhật net/points, refund requests; CHECK cross-row bằng service và test SQL; Payment append-only. Không hạch toán trước khi tiền thực thu/hoàn. Approve reservation bảo vệ tổng obligations, settle một lần. Manual bank reconcile exact amount/reference/BIN/số tài khoản và cùng branch theo D-17b. Gán ManualPaymentId, cập nhật AppliedAmount và audit; giữ PaidAmount và điểm đã ghi. Nếu bất kỳ bằng chứng nào thiếu/mơ hồ/sai hoặc có đường hạch toán xung đột, giữ chưa giải quyết.
- Policy snapshot dùng booking fields; khi đổi lịch giữ policy cũ, reprice với rule/tier hiện hành, update PriceRevision và deactive block revision cũ. Mọi phép tính dùng revision current. Cập nhật audit cũ/mới và invalidate cả ngày cũ/mới.

## 6. Settings và seed fixture

Tất cả số nguyên decimal string invariant, trừ DepositPercent cho phép tối đa 2 chữ số thập phân. Validate đồng thời tất cả, không chấp nhận culture-dependent/NaN. Không hồi tố policy snapshot; MinOnlineLead/MaxDuration dùng setting hiện tại khi tạo/đổi, lockout hiện hành cho lần login tiếp theo; thay setting audit, cache chỉ preview, mutation đọc DB.

| Key | Default | Miền |
|---|---:|---|
| DepositPercent | 30 | 0..100, tối đa 2 chữ số thập phân |
| MinDurationMinutes | 60 | 60, read-only |
| MaxDurationMinutes | 240 | 60..1080, bội 30 |
| DepositDeadlineHours | 2 | 1..24 |
| FreeCancelHours | 24 | 1..168 |
| NoShowGraceMinutes | 30 | 0..120 |
| MaxPendingPerCustomer | 3 | 1..20 |
| LoginMaxAttempts | 5 | 3..10 |
| LoginLockoutMinutes | 15 | 1..120 |
| BankTransferGraceMinutes | 10 | 0..60 |
| MinOnlineLeadMinutes | 30 | 30..1440, bội 30 |

### Fixture development / staging cô lập
- 3 branch Cầu Giấy, Đống Đa, Thanh Xuân; 6 court mỗi branch tên Sân 01..06, 01..04 Standard, 05..06 VIP (chỉ phân loại, không phụ thu riêng v1). Branch/court active; created audit lifecycle. Địa chỉ/phone demo dùng placeholder rõ ràng; không dùng thông tin cá nhân thật. 11 username/role/branch theo PROJECT_OVERVIEW mục 8. Password demo 123456 chỉ môi trường cô lập, không public. Seed user có hash và security stamp; seed không reset mật khẩu/điểm khi chạy lại. Customer 1/2/3 dùng phone test 0900000001/2/3, email example.invalid; tier Vàng/Bạc/Đồng. Opening ledger +1600/+750/+120 unique; TotalPoints tương ứng. Khách lẻ singleton phone NULL, 0 điểm, tier gốc. Tier Đồng 0/0%, Bạc 500/5%, Vàng 1500/10%. Seed không tạo booking/payment/bank transaction thật mặc định; fixture test riêng. Bank account NULL mặc định; fake fixture chỉ bật trong test/demo config với số giả, không QR real.

| DayType | StartMinute | EndMinute | PricePerHour VND |
|---|---:|---:|---:|
| Weekday | 360 | 1020 | 80000 |
| Weekday | 1020 | 1260 | 120000 |
| Weekday | 1260 | 1440 | 80000 |
| Weekend | 360 | 1020 | 100000 |
| Weekend | 1020 | 1260 | 150000 |
| Weekend | 1260 | 1440 | 100000 |

Các giá ngoài ví dụ SRS là fixture tự chọn cho demo, không là giá thương mại. UAT-01 giữ Original 220000, Final 198000, Deposit 60000. Seed idempotent theo natural keys (username, branch+court, tier name, opening key, walk-in unique, settings key); chạy lại không ghi đè dữ liệu đã chỉnh, chỉ seed bộ giá nếu chưa có, không tự sửa bộ giá lỗi. Production chỉ seed settings/tier/hạng gốc/admin mạnh từ secret, bảng giá cần xác nhận thực tế; không seed 11 demo accounts/phone/booking.

## 7. AZ-003 / AZ-004 acceptance

AZ-003: entity/enums, EF Core SqlServer/Design/DataProtection EF 8.0.30 cùng tool đã ghim nếu restore tương thích, AppDbContext, Fluent configs riêng từng entity, design-time factory nếu cần, DI factory và mapping tests (model metadata, FK/delete, precision, unique/filter, checks, enum, rowversion, key types); kiểm DataProtectionKey chính thức, IDataProtectionKeyContext, ngoại lệ hẹp D-17a và controller không dùng DbContext; smoke MVC in-memory không kích hoạt lưu khóa DB. Kiểm metadata ba cột D-17b, CHECK nullability/BIN, chỉ mục cặp định danh và hai quan hệ đối soát độc lập. Không tạo migration/khởi động DB/seed hoặc viết nghiệp vụ ngày này. `dotnet restore --use-lock-file` khi thêm package rồi `--locked-mode`, build Release warnings-as-errors, test và scan thực tế, báo deferred SQL enforcement. Không thêm EF vào Domain/Application. Thay đổi schema phát hiện trong mapping phải báo trước khi sửa contract.

AZ-004: Docker SQL Server 2022, host 14330 bind loopback dev, verify port, volume persistent, strong secret, health/connection; migration InitialCreate sau review schema, không dùng EnsureCreated thay migration; review generated SQL và script idempotent, apply fresh dev/test DB, seed hai lần và verify. Lệnh dự kiến `dotnet ef migrations add InitialCreate --project src/AeroZone.Infrastructure --startup-project src/AeroZone.Web --output-dir Persistence/Migrations`; không chạy với DB Windows/prod. AppDbContext design-time config đọc env/secrets hoặc chuỗi placeholder không credential thật cho model generation; không connect DB trong factory. AZ-005 CI/Testcontainers thật; mapping metadata không thay test DB thật. Không tự xóa DB hoặc force push. Production migration account riêng, app account hạn chế, TLS tin cậy. Chưa chạy bất kỳ migration nào trong tài liệu này.
