# SRS — Đặc tả yêu cầu hệ thống Quản lý Sân Cầu Lông (Web ASP.NET Core)

*Software Requirements Specification · v2.3 · Môn PRN212 · Kế hoạch triển khai hệ thống web*

| Phiên bản | Nội dung | Trạng thái |
|---|---|---|
| 1.0 | Khung yêu cầu, NFR, RBAC, kịch bản UAT | Đã duyệt nội bộ |
| 2.0 | Hợp nhất thanh toán chuyển khoản tự động (VietQR + webhook), BR-17, BR-24; viết lại thành đặc tả thuần web | Bản trước, được thay thế bởi v2.2 |

| 2.1 | Đồng bộ nghiệp vụ, dữ liệu, bảo mật và roadmap greenfield | Bản trước |
| 2.2 | Chốt 19 quyết định và hợp đồng schema sau review Day 01 | APPROVED · 30/11/2026 |
| 2.2.1 | Tu chính D-17a/D-17b về lưu khóa và bằng chứng tài khoản | APPROVED · 30/11/2026 |
| 2.3 | D-20–D-22: đăng nhập đa định danh/Google, OTP, đặt sân nhiều bước và snapshot liên hệ | APPROVED · 30/11/2026 |

> Baseline hiện hành v2.3, nguồn phê duyệt tại DECISIONS.md. AZ-003 v2.2.1 đã nghiệm thu tại `499a1bc`. AZ-003.5 gồm đặc tả và mapping offline; roadmap chỉ rõ các mốc triển khai luồng. .NET 8 chỉ cho PRN212/demo cô lập.

## 1. Giới thiệu

### 1.1. Mục đích
Tài liệu đặc tả đầy đủ **yêu cầu phần mềm** của Hệ thống Quản lý Sân Cầu Lông (Badminton Court Management System – **AeroZone**), xây dựng dưới dạng **ứng dụng web ASP.NET Core 8**. Đây là cơ sở để nhóm phát triển thiết kế và lập trình, để kiểm thử viết test case và nghiệm thu, và để giảng viên/khách hàng đối chiếu phạm vi. Tài liệu chỉ mô tả **hệ thống phải làm gì** (WHAT); cách thực hiện nằm ở tài liệu SDS đi kèm.

### 1.2. Phạm vi sản phẩm
**Trong phạm vi**
- Quản lý chuỗi 3 chi nhánh, 18 sân; lịch sân dạng ma trận 36 slot × 30 phút (06:00–24:00).
- Đặt sân tại quầy, nhận sân nhanh (walk-in), lịch cố định 4 tuần, đặt sân trực tuyến cho khách hàng.
- Tính giá theo khung giờ/loại ngày, chiết khấu hạng hội viên, đặt cọc 30%, thanh toán, hoàn cọc, hóa đơn in.
- **Thanh toán cọc bằng chuyển khoản ngân hàng, tự động xác nhận** (mã VietQR + thông báo biến động số dư).
- Hội viên: tích điểm, tự động nâng hạng.
- Báo cáo doanh thu, tỷ lệ lấp đầy, top khách hàng.
- Phân quyền 4 vai trò (Admin, Manager, Staff, Customer) có giới hạn theo chi nhánh.
- Đồng bộ lịch thời gian thực, tác vụ nền, nhật ký hoạt động (audit), bảo mật ứng dụng web.

**Ngoài phạm vi v1.0**: xem mục 2.8.

### 1.3. Thuật ngữ và viết tắt
| Thuật ngữ | Giải thích |
|---|---|
| AeroZone | Badminton Court Management System |
| Slot | Ô thời gian 30 phút; một ngày có 36 slot (06:00–24:00) |
| Booking | Đơn đặt sân (một sân, một khoảng liền mạch trong một ngày) |
| Walk-in | Khách vãng lai đến chơi ngay, không đặt trước |
| Cọc (Deposit) | 30% tổng tiền sau chiết khấu, làm tròn lên bội số 1.000 ₫ |
| Gap Rule | Quy tắc cấm để khoảng trống đúng 30 phút (BR-04) |
| PayRef | Mã thanh toán gắn với một đơn, đặt trong nội dung chuyển khoản để hệ thống tự khớp đơn |
| Webhook | Yêu cầu HTTP do nhà cung cấp thông báo chuyển khoản gửi tới hệ thống khi có tiền vào tài khoản |
| Branch-scoping | Giới hạn dữ liệu theo chi nhánh của người dùng |
| RBAC | Phân quyền theo vai trò |
| IDOR | Truy cập chéo dữ liệu bằng cách đổi ID |
| CSRF / XSS | Tấn công giả mạo yêu cầu / chèn mã script |
| MoSCoW | Must / Should / Could – thang ưu tiên |
| RTM | Ma trận truy vết yêu cầu |
| UAT | Kiểm thử nghiệm thu |

### 1.4. Tài liệu tham chiếu
1. SDS – Đặc tả thiết kế hệ thống AeroZone (đi kèm).
2. PROJECT_OVERVIEW.md – tổng quan dự án.
3. OWASP ASVS 4.0 (mức L2) và OWASP Top 10 – 2021.
4. Nghị định 13/2023/NĐ-CP về bảo vệ dữ liệu cá nhân – làm căn cứ cho yêu cầu quyền riêng tư (đối chiếu văn bản hiện hành khi triển khai thật).
5. ISO/IEC/IEEE 29148:2018 – khuôn mẫu cấu trúc tài liệu yêu cầu.

### 1.5. Quy ước
**Mã định danh**: `FR-<MODULE>-nn` (chức năng), `NFR-<NHÓM>-nn` (phi chức năng), `BR-nn` (quy tắc nghiệp vụ), `UC-nn` (use case), `A-nn` (giả định), `D-nn` (điểm cần chốt), `R-nn` (rủi ro).

**Ưu tiên**: **M** = Must (bắt buộc v1.0), **S** = Should (nên có), **C** = Could (nếu còn thời gian). "Phải" = bắt buộc; "nên" = khuyến nghị; "có thể" = tùy chọn.

## 2. Mô tả tổng quan

### 2.1. Bối cảnh và mục tiêu
Chuỗi sân cầu lông 3 chi nhánh cần một hệ thống thống nhất để: (1) lễ tân ở nhiều chi nhánh/nhiều máy cùng thao tác trên **một lịch duy nhất, đồng bộ tức thời**; (2) khách hàng **tự đặt sân và chuyển khoản cọc** trên điện thoại mà không phải gọi điện; (3) chủ chuỗi nắm doanh thu, công suất theo chi nhánh; (4) mọi tiền cọc, hoàn cọc, điểm thưởng được ghi nhận **chính xác và có thể truy vết**.

**Mục tiêu đo được**: không có đơn đặt trùng; thao tác phổ biến của lễ tân ≤ 3 lần nhấp; đơn chuyển khoản tự xác nhận ≤ 10 giây sau khi tiền về; mọi số liệu báo cáo khớp truy vấn SQL độc lập.

### 2.2. Ngữ cảnh hệ thống
```
 Khách hàng (trình duyệt/điện thoại) ─┐
 Lễ tân (PC tại quầy)  ───────────────┼── HTTPS ──▶ [ AeroZone Web – ASP.NET Core 8 ] ──▶ SQL Server
 Quản lý / Admin  ────────────────────┘                │  ├─ SignalR  (đồng bộ lịch realtime)
                                                       │  ├─ Background workers (hủy quá hạn cọc, NoShow, đối soát)
 Ngân hàng ─▶ Nhà cung cấp thông báo ─▶ webhook ───────┤  ├─ Webhook thanh toán (HTTPS công khai)
                                                       ├──▶ Google OIDC và Email/SMS OTP (fake tại gate demo)
                                                       └──▶ Máy in (qua hộp thoại in của trình duyệt)
```

### 2.3. Các nhóm chức năng
| Mã | Module | Mô tả ngắn | Vai trò chính |
|---|---|---|---|
| M1 | Xác thực & Tài khoản | Đăng nhập đa định danh, Google, OTP, đăng ký, khôi phục, khóa tạm | Tất cả |
| M2 | Chi nhánh & Sân | CRUD chi nhánh, sân | Admin, Manager |
| M3 | Người dùng & Nhân sự | Cấp/khóa tài khoản Manager, Staff | Admin, Manager |
| M4 | Bảng giá, Hạng thẻ, Cấu hình | PriceRule, MembershipTier, SystemSetting | Admin |
| M5 | Lịch sân ma trận | Lưới 36 slot × sân, realtime | Admin, Manager, Staff |
| M6 | Đặt sân | Tại quầy, walk-in, lịch cố định | Staff, Manager, Admin |
| M7 | Vòng đời đơn, Thanh toán, Hóa đơn | Duyệt cọc, check-in, thu tiền, hủy/hoàn, in | Staff, Manager, Admin |
| M8 | Cổng khách hàng | Tìm sân, đặt online, lịch sử, đổi/hủy | Customer |
| M9 | Hội viên & Khách hàng | Hồ sơ, điểm thưởng, nâng hạng | Staff, Customer |
| M10 | Báo cáo & Thống kê | KPI, biểu đồ, top khách, xuất file | Admin, Manager |
| M11 | Hệ thống | Audit log, tác vụ nền, seeding, health | Admin, hệ thống |
| M12 | Thanh toán chuyển khoản tự động | VietQR, webhook, khớp đơn, đối soát | Customer, Manager, Admin, hệ thống |

### 2.4. Đối tượng người dùng
| Vai trò | Mục tiêu chính | Thiết bị | Tần suất |
|---|---|---|---|
| **Admin** | Quản trị toàn chuỗi: chi nhánh, giá, hạng thẻ, nhân sự, báo cáo so sánh, cấu hình tài khoản nhận tiền | PC/Laptop | Hàng ngày–tuần |
| **Manager** | Điều hành 1 chi nhánh: sân, nhân viên, doanh thu, đối soát chuyển khoản | PC/Laptop/Tablet | Hàng ngày |
| **Staff (Lễ tân)** | Đặt sân tại quầy, check-in, thu tiền, in hóa đơn; thao tác nhanh (≤ 3 nhấp) | PC cố định tại quầy | Liên tục theo ca |
| **Customer** | Tìm sân trống, đặt online, chuyển khoản cọc, theo dõi đơn, điểm thưởng | Điện thoại (chủ yếu) | Vài lần/tuần |
| **Guest** | Xem thông tin chi nhánh, bảng giá; đăng ký/đăng nhập | Mọi thiết bị | – |
| **Hệ thống** | Tự hủy đơn quá hạn cọc, đánh dấu vắng mặt, xử lý thông báo chuyển khoản, đối soát định kỳ | – | Mỗi phút |

### 2.5. Môi trường vận hành
- **Máy chủ**: ASP.NET Core 8 (Kestrel) sau Nginx/IIS hoặc container Docker; Windows Server hoặc Linux; **địa chỉ HTTPS công khai** để nhận webhook.
- **CSDL**: Microsoft SQL Server 2019/2022.
- **Trình duyệt**: 2 phiên bản mới nhất của Chrome, Edge, Firefox, Safari; iOS Safari ≥ 16; Android Chrome ≥ 110.
- **Màn hình**: Desktop ≥ 1280 px (tối ưu vận hành), tablet 768–1279 px, mobile ≥ 360 px (tối ưu cổng khách hàng).
- **Mạng**: HTTPS bắt buộc; băng thông tối thiểu 2 Mbps/điểm truy cập.

### 2.6. Ràng buộc
| Mã | Ràng buộc |
|---|---|
| C-01 | Nền tảng bắt buộc: .NET 8 LTS, ASP.NET Core, EF Core 8, SQL Server (yêu cầu môn học PRN212). |
| C-02 | Giữ BR-01…BR-29 và kiểm theo RTM; repo greenfield không có bộ test legacy được xác minh. Test nghiệp vụ module phải xanh trước UI module. |
| C-03 | Mật khẩu băm BCrypt; tuyệt đối không lưu mật khẩu thô. |
| C-04 | Giao diện tiếng Việt; tiền tệ VND, định dạng `1.234.000 ₫`; ngày `dd/MM/yyyy`, giờ 24h. |
| C-05 | Chỉ bắt buộc một nhà cung cấp thông báo chuyển khoản (có môi trường thử; phí vận hành do chủ sân quyết định – D-01); Email/SMS OTP dùng Fake Provider trong Dev/test; provider thật cần qua gate AZ-029. |
| C-06 | Hệ thống không giữ tiền và không xử lý thẻ: tiền chuyển khoản đi thẳng vào tài khoản ngân hàng của chủ sân. |

### 2.7. Giả định
| Mã | Giả định |
|---|---|
| A-01 | Một múi giờ vận hành duy nhất Asia/Ho_Chi_Minh (UTC+7); giờ chơi và mốc nghiệp vụ lưu datetime2 giờ Việt Nam, chuyển đổi rõ ràng từ timestamp ngân hàng có offset; không phụ thuộc timezone máy chủ. |
| A-02 | Giờ mở/đóng cửa cố định 06:00–24:00, chưa cấu hình riêng theo chi nhánh hay ngày lễ. |
| A-03 | Thanh toán tại quầy do nhân viên xác nhận (tiền mặt/chuyển khoản); chuyển khoản của khách đặt online được tự động xác nhận (M12). Không tích hợp cổng thanh toán thẻ/ví; không tự hoàn tiền. |
| A-04 | Email/SĐT khi đăng ký trùng hồ sơ khách vãng lai chưa liên kết tài khoản: **không tự liên kết**, hướng dẫn liên hệ quầy. |
| A-05 | Lịch cố định sinh Pending nếu cọc >0, Confirmed nếu cọc 0; thu cọc từng đơn, không đổi từng đơn Fixed. |
| A-06 | Walk-in không yêu cầu cọc (`DepositAmount = 0`), thanh toán khi kết thúc; gắn hồ sơ khách chọn/tạo nhanh hoặc hồ sơ "Khách lẻ" (vì `Booking.CustomerId` không null). |
| A-07 | BookingCode BK{yyyyMMdd}-{seq:D3} theo ngày chơi lúc tạo, bất biến khi đổi lịch; sequence atomic, D3 độ rộng tối thiểu. |
| A-08 | Hạng thẻ chỉ tăng, không tự giảm. |
| A-09 | Check-in từ Start−30 phút, now < End và now <= Start+snapshot NoShowGraceMinutes. |
| A-10 | Doanh thu báo cáo theo tiền thực thu (Deposit + Final − Refund theo `PaymentTime`). |
| A-11 | Đổi cùng đơn Single, cùng branch/duration, trước ngưỡng FreeCancelHours snapshot, theo UC-21 và R1. |
| A-12 | Round Original và Final nguyên VND AwayFromZero; block giữ 0.5 VND, cọc ceil/cap theo R2. |
| A-13 | v1.0 chạy 1 instance máy chủ web; thiết kế không cản trở scale-out về sau. |
| A-14 | Mỗi chi nhánh một tài khoản nhận riêng, snapshot trên booking; R3–R4. |

### 2.8. Ngoài phạm vi (v1.0)
- Thanh toán bằng thẻ/ví điện tử qua cổng (VNPay, MoMo, ZaloPay) và tự động hoàn tiền.
- Ứng dụng di động native, push notification, SMS tiếp thị và Zalo OA. SMS OTP thuộc M1.
- Quản lý kho/dịch vụ phụ (bán nước, cho thuê vợt), lương nhân viên.
- Giá động theo ngày lễ/khuyến mãi/voucher; đa ngôn ngữ giao diện (chỉ chuẩn bị resource file).
- Đa tenant (nhiều doanh nghiệp độc lập trên cùng hệ thống).
- Hóa đơn điện tử theo quy định thuế (hệ thống chỉ in phiếu thanh toán).

## 3. Mô hình use case

### 3.1. Danh sách use case
| UC | Tên | Actor chính | Module | Ưu tiên |
|---|---|---|---|---|
| UC-01 | Đăng nhập | Tất cả | M1 | M |
| UC-02 | Đăng xuất | Tất cả | M1 | M |
| UC-03 | Đăng ký tài khoản khách hàng | Guest | M1 | M |
| UC-04 | Đổi mật khẩu | Tất cả | M1 | M |
| UC-05 | Quản lý chi nhánh | Admin | M2 | M |
| UC-06 | Quản lý sân đấu | Admin, Manager | M2 | M |
| UC-07 | Quản lý tài khoản nhân sự | Admin, Manager | M3 | M |
| UC-08 | Cấu hình bảng giá | Admin | M4 | M |
| UC-09 | Cấu hình hạng thẻ hội viên | Admin | M4 | M |
| UC-10 | Cấu hình tham số hệ thống | Admin | M4 | M |
| UC-11 | Xem lịch sân ma trận | Staff, Manager, Admin | M5 | M |
| UC-12 | Đặt sân tại quầy | Staff, Manager, Admin | M6 | M |
| UC-13 | Nhận sân nhanh (walk-in) | Staff, Manager, Admin | M6 | M |
| UC-14 | Đăng ký lịch cố định 4 tuần | Staff, Manager, Admin | M6 | M |
| UC-15 | Hủy lịch cố định | Staff, Manager, Admin | M6 | M |
| UC-16 | Ghi nhận tiền cọc / duyệt đơn | Staff, Manager, Admin | M7 | M |
| UC-17 | Check-in | Staff, Manager, Admin | M7 | M |
| UC-18 | Thu tiền nốt & hoàn tất đơn | Staff, Manager, Admin | M7 | M |
| UC-19 | In hóa đơn | Staff, Manager, Admin | M7 | M |
| UC-20 | Hủy đơn & hoàn cọc | Staff, Manager, Admin, Customer | M7/M8 | M |
| UC-21 | Đổi lịch chơi | Customer, Staff | M7/M8 | S |
| UC-22 | Quản lý hồ sơ khách hàng | Staff, Manager, Admin | M9 | M |
| UC-23 | Tìm sân trống | Customer | M8 | M |
| UC-24 | Đặt sân trực tuyến | Customer | M8 | M |
| UC-25 | Xem lịch sử đặt sân | Customer | M8 | M |
| UC-26 | Xem điểm thưởng & hạng thẻ | Customer | M8/M9 | M |
| UC-27 | Xem báo cáo kinh doanh | Admin, Manager | M10 | M |
| UC-28 | Xuất báo cáo CSV/Excel | Admin, Manager | M10 | S |
| UC-29 | Tự động hủy đơn quá hạn cọc | Hệ thống | M11 | M |
| UC-30 | Tự động đánh dấu vắng mặt (NoShow) | Hệ thống | M11 | S |
| UC-31 | Xem nhật ký hoạt động (audit) | Admin | M11 | M |
| UC-32 | Thanh toán cọc bằng chuyển khoản tự động | Customer, Hệ thống | M12 | M |
| UC-33 | Xử lý thông báo chuyển khoản | Hệ thống | M12 | M |
| UC-34 | Đối soát giao dịch ngân hàng | Manager, Admin | M12 | M |
| UC-35 | Cấu hình tài khoản nhận tiền | Admin | M12 | M |
| UC-36 | Google Login và đăng ký lần đầu | Guest | M1 | M |
| UC-37 | Xác thực/thay đổi email hoặc SĐT | Guest trong luồng đăng ký, Customer sở hữu hồ sơ | M1/M9 | M |
| UC-38 | Khôi phục mật khẩu bằng OTP | Guest (Customer) | M1 | M |
| UC-39 | Liên kết hoặc gỡ phương thức đăng nhập | Customer | M1 | M |
| UC-40 | Cập nhật phone tài khoản khi đặt sân | Customer | M8/M9 | M |

### 3.2. Phân rã theo actor
```
Guest      : UC-03, UC-01, UC-36,37,38, xem /prices và thông tin chi nhánh
Customer   : UC-01,02,04  UC-23,24,25,26  UC-32,37,39,40  UC-20 (đơn của mình)  UC-21
Staff      : UC-01,02,04  UC-11,12,13,14,15  UC-16,17,18,19,20,21  UC-22
Manager    : mọi UC của Staff + UC-06, UC-07 (trong chi nhánh mình) + UC-27,28 + UC-34 (chi nhánh mình)
Admin      : mọi UC của Manager (toàn hệ thống) + UC-05,08,09,10,31,35
Hệ thống   : UC-29, UC-30, UC-33
```

## 4. Yêu cầu chức năng chi tiết

Mỗi yêu cầu có tiêu chí nghiệm thu (AC) kiểm chứng được. Mọi kiểm tra quyền và nghiệp vụ **phải thực thi ở phía server**; kiểm tra ở trình duyệt chỉ hỗ trợ trải nghiệm.

### 4.1. M1 – Xác thực & Tài khoản
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-AUTH-01 | Admin/Manager/Staff dùng username + mật khẩu; Customer dùng username hoặc email/SĐT đã xác thực + mật khẩu, hoặc Google OIDC. Chuyển đích theo vai trò. | M | Phân giải duy nhất theo R6; sai, mơ hồ hoặc chưa verified → lỗi chung; OTP không thay mật khẩu lúc đăng nhập. |
| FR-AUTH-02 | Mật khẩu local băm BCrypt (work factor ≥11), không lưu/log thô. `PasswordHash` có thể NULL chỉ cho Customer Google-only. | M | Hash local hợp lệ; tài khoản vận hành có hash; Google-only không đi qua BCrypt thành công. |
| FR-AUTH-03 | Khóa tạm 15 phút sau 5 lần sai liên tiếp; Admin có thể mở khóa sớm. | M | Lần sai thứ 6 báo bị khóa dù nhập đúng; sau 15 phút đăng nhập lại được. |
| FR-AUTH-04 | Tài khoản `IsActive = false` không đăng nhập được; phiên đang mở bị vô hiệu trong ≤ 60 giây. | M | Khóa tài khoản đang online → thao tác kế tiếp bị chuyển về trang đăng nhập. |
| FR-AUTH-05 | Đăng xuất bằng `POST` có token chống CSRF, hủy cookie phiên. | M | Sau đăng xuất, nút Back không xem lại được trang cần quyền (`Cache-Control: no-store`). |
| FR-AUTH-06 | Đăng ký email+mật khẩu, SĐT+mật khẩu hoặc Google. Họ tên và ít nhất một liên hệ xác thực bắt buộc; từng liên hệ chỉ dùng sau khi xác thực. Local yêu cầu mật khẩu và xác nhận khớp, ≥8 ký tự có chữ/số; username nội bộ tự sinh. | M | Tạo User/Customer Đồng, 0 điểm cùng transaction sau xác thực, thêm ExternalLogin khi Google. Liên hệ thứ hai chưa verified chỉ giữ trong flow tạm. Pending registration không giữ chỗ liên hệ. |
| FR-AUTH-07 | Email/SĐT trùng hồ sơ khác không tự gắn tài khoản hoặc hồ sơ vãng lai (A-04). | M | Hướng dẫn kênh hỗ trợ phù hợp, không lộ danh tính chủ hồ sơ. |
| FR-AUTH-08 | Đổi mật khẩu xác thực lại bằng mật khẩu cũ khi có, hoặc proof Google cho bước thiết lập local theo UC-39. Đổi/reset mật khẩu cập nhật SecurityStamp và vô hiệu phiên khác. | M | Phiên thiết bị khác mất hiệu lực trong ≤60 giây. |
| FR-AUTH-09 | Tài khoản do Admin/Manager cấp hoặc đặt lại buộc đổi mật khẩu ở lần đăng nhập đầu. | S | Chưa đổi thì mọi trang khác đều chuyển về trang đổi mật khẩu. |
| FR-AUTH-10 | Customer khôi phục mật khẩu qua email hoặc SĐT đã xác thực, với challenge `ResetPassword` và phản hồi chống dò tài khoản. Quy trình reset của nhân sự giữ FR-USR-04. | M | OTP đúng scope cho phép đặt mật khẩu mới một lần; mã registration không dùng reset; SecurityStamp đổi khi commit. |
| FR-AUTH-11 | "Ghi nhớ đăng nhập": chỉ Customer (14 ngày); vai trò vận hành không có tùy chọn này. | S | Cookie Admin/Manager/Staff luôn là phiên hết hạn trượt ngắn. |
| FR-AUTH-12 | Chưa đăng nhập → chuyển `/account/login?returnUrl=`; thiếu quyền → trang 403. `returnUrl` chỉ nhận đường dẫn nội bộ. | M | `returnUrl=https://evil.com` bị bỏ qua. |
| FR-AUTH-13 | Google chỉ cho Customer; xác minh token/flow phía server, nhận diện bằng Google Subject, không cấp quyền từ claim. Email Google đáng tin theo R6/SDS §8.1 được dùng mà không gửi thêm email OTP. | M | Callback sai issuer/audience/state/nonce bị từ chối; Google email trùng không tự liên kết. |
| FR-AUTH-14 | OTP dùng chung cho đăng ký, xác thực/đổi email, xác thực/đổi SĐT và reset. Sáu chữ số ngẫu nhiên mật mã, hạn đúng 15 phút, HMAC có phiên bản, scope gắn User/phiên, đích, channel, purpose và thao tác. | M | Mã sai scope, quá hạn, đã dùng, invalidated hoặc hết lượt đều thất bại. Hai request song song chỉ consume một lần. |
| FR-AUTH-15 | Server kiểm tối thiểu 30 giây trước resend; lỗi/timeout vẫn tính quota và giữ mã cũ; tối đa 5 lần sai/challenge, 5 suất gửi/giờ/đích/mục đích và giới hạn IP/tài khoản. Resend thành công vô hiệu mã cũ; bộ đếm tích lũy không reset. | M | Kiểm biên 30s, 15 phút, commit lần sai thứ 5, suất thứ 6, resend lỗi giữ mã cũ và callback muộn không kích hoạt challenge. |
| FR-AUTH-16 | Customer liên kết/gỡ phương thức xác thực chỉ khi chứng minh cả AeroZone và Google, mọi thay đổi khóa theo scope và cập nhật stamp. Không gỡ phương thức cuối hoặc dùng external identity cho vai trò vận hành. | M | Trùng subject, khác chủ, replay hoặc gỡ phương thức cuối đều từ chối. |
| FR-AUTH-17 | Email OTP Provider và SMS OTP Provider tách riêng. Fake chỉ Dev/test; Production từ chối Fake; secrets ngoài Git và redaction OTP/token. | M | Dev/test dùng fake; cấu hình Production với fake thất bại; provider thật qua gate AZ-029. |

### 4.2. M2 – Chi nhánh & Sân đấu
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-BC-01 | Admin thêm/sửa chi nhánh: tên (duy nhất), địa chỉ, hotline, trạng thái. | M | Trùng tên → lỗi; hotline sai định dạng → lỗi. |
| FR-BC-02 | Không xóa cứng chi nhánh đã có sân/nhân sự/đơn; chỉ tạm dừng (`IsActive = false`). | M | Không có nút "Xóa"; tạm dừng được. |
| FR-BC-03 | Chặn tạm dừng branch/court còn Pending/Confirmed/CheckedIn chưa xử lý hoặc lịch cố định active; audit lifecycle. | S | Bị chặn kèm đơn/lịch cản trở. |
| FR-BC-04 | Thêm/sửa sân theo branch scope, loại Standard/VIP, không chuyển branch của sân đã tạo. | M | Branch trái quyền 403; unique tên theo branch. |
| FR-BC-05 | Sân tạm ngưng không xuất hiện ở lịch đặt mới và tìm kiếm; đơn cũ giữ nguyên. | M | Sân ngưng không có cột trên lưới lịch hôm nay. |
| FR-BC-06 | Danh sách có tìm kiếm, lọc, sắp xếp, phân trang phía server (20 dòng/trang). | M | 1.000 bản ghi tải < 1 giây. |

### 4.3. M3 – Người dùng & Nhân sự
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-USR-01 | Admin tạo/sửa/khóa Manager và Staff ở mọi chi nhánh; Manager chỉ tạo/sửa/khóa Staff của chi nhánh mình. | M | Manager gọi API tạo Manager → 403. |
| FR-USR-02 | `BranchId` bắt buộc với Manager/Staff; phải `NULL` với Admin và Customer. | M | Vi phạm → lỗi validate ở cả form lẫn ràng buộc DB. |
| FR-USR-03 | Manager không xem, sửa, khóa Admin hoặc Manager khác. | M | Danh sách của Manager không có các vai trò đó. |
| FR-USR-04 | Admin/Manager đặt lại mật khẩu (sinh mật khẩu tạm hiển thị một lần, bật bắt buộc đổi). | S | Mật khẩu tạm không hiện lại sau khi đóng hộp thoại. |
| FR-USR-05 | Không tự khóa/hạ quyền chính mình; luôn còn ít nhất một Admin hoạt động. | M | Admin cuối cùng không thể khóa chính mình. |
| FR-USR-06 | Tên đăng nhập duy nhất (không phân biệt hoa thường), 4–30 ký tự `[a-z0-9._]`. | M | Trùng `Admin`/`admin` → lỗi. |

### 4.4. M4 – Bảng giá, Hạng thẻ, Cấu hình
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-PRC-01 | Admin quản lý `PriceRule`: loại ngày (Weekday/Weekend), phút bắt đầu, phút kết thúc, đơn giá/giờ. | M | `StartMinute < EndMinute`; CRUD đầy đủ. |
| FR-PRC-02 | Kiểm tra BR-10: cùng loại ngày không chồng lấn, phủ kín 360→1440. Huy hiệu xanh/đỏ cập nhật tức thời khi chỉnh. | M | Thiếu 17:00–18:00 → huy hiệu đỏ, liệt kê khoảng hở. |
| FR-PRC-03 | Lưu theo "bộ" cho từng loại ngày trong một giao dịch; bộ không hợp lệ không được lưu. | M | Lưu thất bại giữa chừng → bảng giá cũ giữ nguyên. |
| FR-PRC-04 | Giá mới chỉ áp dụng đơn tạo/đổi lịch sau đó; snapshot cũ không đổi ngoài lần đổi lịch có audit. | M | Đổi giá không đổi đơn cũ. |
| FR-PRC-05 | Trang công khai `/prices` hiển thị bảng giá hiện hành. | S | Guest xem được. |
| FR-TIER-01 | Admin quản lý hạng thẻ: tên duy nhất, `MinPoints`, `DiscountPercent` (0–100), mô tả. Phải có hạng `MinPoints = 0`; `MinPoints` duy nhất; hạng cao hơn không có chiết khấu thấp hơn. | M | Xóa/sửa làm mất hạng gốc → bị chặn. |
| FR-TIER-02 | Đổi ngưỡng/chiết khấu không hạ hạng; đánh giá nâng hạng khi biến động điểm. | S | Khách đang Vàng vẫn giữ Vàng. |
| FR-SET-01 | 11 settings theo miền DATABASE_DESIGN; MinDurationMinutes chỉ đọc 60; policy snapshot theo R1. | M | Giá trị ngoài miền bị từ chối. |
| FR-SET-02 | Cache tham số 60 giây và xóa cache ngay khi lưu. | S | Sửa tỷ lệ cọc → đơn tạo ngay sau đó dùng giá trị mới. |

### 4.5. M5 – Lịch sân ma trận
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-SCH-01 | Lưới 36 hàng slot × N cột sân theo (chi nhánh, ngày). | M | 6 sân → 6 cột × 36 hàng; dữ liệu ≤ 300 ms (p95). |
| FR-SCH-02 | Staff/Manager bị khóa cứng chi nhánh của mình; Admin có bộ chọn chi nhánh. | M | Staff đổi `branchId` trên URL → 403. |
| FR-SCH-03 | Màu theo trạng thái: Pending `#F59E0B`, Confirmed `#2563EB`, CheckedIn `#10B981`, Completed `#6B7280`, NoShow `#EF4444`; **kèm nhãn chữ/biểu tượng**, không chỉ dựa vào màu. | M | Có chú giải; người mù màu phân biệt được qua nhãn. |
| FR-SCH-04 | Nhấp ô trống → mở khung đặt sân (offcanvas) điền sẵn sân và giờ. | M | Một nhấp mở form; chọn giờ kết thúc bằng bàn phím được. |
| FR-SCH-05 | Nhấp khối booking → khung chi tiết với các hành động hợp lệ theo trạng thái và vai trò. | M | Nút không hợp lệ bị ẩn **và** server từ chối nếu gọi trực tiếp. |
| FR-SCH-06 | Chuyển ngày: Hôm nay/Trước/Sau/chọn ngày; phím tắt ← →. | M | Đổi ngày không tải lại toàn trang. |
| FR-SCH-07 | Ô quá khứ làm mờ và không đặt trước được (walk-in theo BR-05 vẫn được). | M | Nhấp ô quá khứ không mở form đặt trước. |
| FR-SCH-08 | Đồng bộ realtime: thay đổi từ máy khác xuất hiện ≤ 2 giây; mất kết nối thì cảnh báo và tự dự phòng polling 15 giây. | S | Máy A đặt, máy B thấy ngay không cần F5. |
| FR-SCH-09 | Đường kẻ "bây giờ" và tự cuộn tới giờ hiện tại khi xem hôm nay. | C | – |
| FR-SCH-10 | Responsive: tablet cuộn ngang, cột giờ và hàng sân dính (sticky). | M | Dùng được trên iPad ngang. |
| FR-SCH-11 | Booking nhiều slot hiển thị gộp một khối: mã đơn, tên khách, SĐT, trạng thái thanh toán. | M | Booking 2 giờ = 4 slot gộp. |

### 4.6. M6 – Đặt sân
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-BKG-01 | Đặt tại quầy: sân, ngày, giờ bắt đầu/kết thúc, khách (tìm theo SĐT/tên hoặc tạo nhanh), ghi chú. | M | Tạo xong, khối booking xuất hiện trên lưới. |
| FR-BKG-02 | Kiểm BR-01 → BR-05 ở server; lỗi trả theo mã chuẩn (Phụ lục A), hiển thị ngay dưới trường liên quan. | M | Mỗi BR có test tương ứng. |
| FR-BKG-03 | Xem trước giá thời gian thực (BR-07/08/09/11): giá gốc, chiết khấu, tiền cọc; endpoint không ghi DB, debounce 250 ms. | M | Đổi giờ kết thúc → giá cập nhật < 500 ms. |
| FR-BKG-04 | Tạo đơn trong giao dịch `Serializable` (BR-06). Xung đột/deadlock → tự thử lại tối đa 3 lần; vẫn thất bại → báo "Khung giờ vừa được người khác đặt" và làm mới lưới. | M | 50 request đồng thời cùng ô: đúng 1 thành công. |
| FR-BKG-05 | Mã đơn `BK{yyyyMMdd}-{seq:D3}` duy nhất, sinh trong cùng giao dịch (A-07). | M | Không trùng mã khi tải đồng thời. |
| FR-BKG-06 | Nhận sân nhanh (walk-in): chọn sân trống + thời lượng; giờ bắt đầu = giờ hiện tại làm tròn xuống 30 phút; trạng thái `CheckedIn`; `BookingType = WalkIn` (A-06). | M | 17:18 → bắt đầu 17:00. |
| FR-BKG-07 | Tạo nhanh khách: họ tên + SĐT duy nhất. | M | SĐT trùng → gợi ý chọn hồ sơ đã có. |
| FR-BKG-08 | Danh sách đơn: lọc ngày/trạng thái/sân/mã/SĐT, sắp xếp, phân trang, phạm vi theo chi nhánh. | M | Staff chỉ thấy đơn chi nhánh mình. |
| FR-BKG-09 | Chi tiết giá block, lịch sử thanh toán/trạng thái. | S | Round tổng block khớp OriginalAmount; hiển thị chênh làm tròn. |
| FR-BKG-10 | Lưu ContactName/ContactPhone lúc tạo Booking. Online bắt buộc phone, tại quầy gồm ngoại lệ walk-in khách lẻ. | M | Đổi profile/đổi lịch không đổi liên hệ của đơn cũ. |
| FR-FIX-01 | Đăng ký lịch cố định: sân, khách, thứ, giờ, ngày bắt đầu → sinh đơn cho 4 tuần kế tiếp (BR-18). | M | Sinh đúng 4 đơn khi không xung đột. |
| FR-FIX-02 | Mỗi tuần kiểm BR-01..05 độc lập; tuần xung đột bị bỏ qua, màn hình kết quả nêu rõ tuần tạo được/bị bỏ và lý do. | M | Trùng 1 tuần → tạo 3, bỏ 1, báo lý do. |
| FR-FIX-03 | Hủy lịch cố định (BR-19): hủy đơn tương lai chưa check-in, giữ nguyên đơn quá khứ; hoàn cọc từng đơn theo BR-14. | M | Đơn `Completed` không bị đổi. |
| FR-FIX-04 | Chạy lại sinh lịch không tạo đơn trùng (idempotent). | M | Bấm "Sinh lịch" hai lần → không phát sinh đơn thừa. |
| FR-FIX-05 | Gia hạn thêm 4 tuần cho lịch cố định đang hoạt động. | C | – |

### 4.7. M7 – Vòng đời đơn, Thanh toán, Hóa đơn
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-LIF-01 | Chỉ cho phép các chuyển trạng thái trong bảng 6.2; chuyển khác bị từ chối kèm mã `BKG_INVALID_STATE`. | M | Test ma trận 6×6. |
| FR-LIF-02 | Ghi nhận tiền cọc → `Pending` → `Confirmed` (BR-12). | M | Cọc thiếu → vẫn `Pending`. |
| FR-LIF-03 | Check-in Confirmed theo cửa sổ R1. | S | Ngoài cửa sổ hoặc End đã tới → lỗi. |
| FR-LIF-04 | Hoàn tất `CheckedIn` khi `PaidAmount` trừ nghĩa vụ hoàn đang mở ≥ `FinalAmount`, ghi điểm nếu đủ điều kiện và xét nâng hạng trong cùng giao dịch (BR-13/15/16). | M | Lỗi giữa chừng → không đổi gì (atomic). |
| FR-LIF-05 | Hủy theo R1/R2, tạo RefundRequest; Manager/Admin xác nhận thực trả mới ghi Payment Refund. | M | Doanh thu chỉ giảm khi thực trả. |
| FR-LIF-06 | NoShow theo R1, giữ tối đa cọc, hoàn phần thu trước vượt cọc. | S | Không cộng điểm; yêu cầu hoàn đúng. |
| FR-LIF-07 | Đổi lịch (UC-21, A-11). | S | Xem UC-21. |
| FR-PAY-01 | Thu tại quầy Cash/BankTransfer amount>0 không vượt Final-PaidAmount; hoàn qua RefundRequest, R2/R4. | M | Thu vượt PAY_EXCEEDS; không tạo Payment 0. |
| FR-PAY-02 | Khóa idempotency scoped actor/operation/key, hash payload chuẩn hóa, kiểm quyền trước replay. | M | Cùng key khác payload → 409; không thu hai lần. |
| FR-PAY-03 | Thu chuyển khoản tay theo R4: đơn có PayRef không ghi lại tiền chưa đối soát qua inbox; đơn không PayRef chỉ ghi tay khi có chứng từ đã xác minh, lưu BIN và số tài khoản nhận thực tế theo D-17b. | S | Thiếu tham chiếu chính xác thì giữ inbox chưa giải quyết; không thu trùng. |
| FR-PAY-04 | Payment append-only; chỉnh sai có chứng từ thực thu/thực hoàn, Manager/Admin đúng scope, lý do/audit. | M | Không có sửa/xóa Payment. |
| FR-INV-01 | Hóa đơn HTML in được, khổ A5 và biên lai 80 mm: chi nhánh, mã đơn, sân, khung giờ, chi tiết giá, chiết khấu, cọc, đã thu, còn lại, thu ngân, thời điểm in. | M | In thử đúng khổ trên Chrome/Edge. |
| FR-INV-02 | Xem trước trên trang rồi mới in bằng hộp thoại in của trình duyệt. | M | Thanh điều hướng/nút không xuất hiện trên bản in. |
| FR-INV-03 | Tải hóa đơn PDF. | C | – |
| FR-INV-04 | Nhãn "Tạm tính" cho đơn chưa hoàn tất, "Đã thanh toán" khi `Completed` kèm số thực thu sau điều chỉnh hoàn tiền. Phiếu nội bộ thể hiện riêng tiền đang chờ hoàn và tiền đã thực hoàn. Từ lần phát hành thứ hai có dấu "BẢN IN LẠI". | S | Xem trước không phát sinh audit in. |

### 4.8. M8 – Cổng khách hàng
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-POR-01 | Chọn chi nhánh/ngày, xem lưới sân và slot 30 phút, chọn slot liên tục. Kiểm BR-01…05 và lead time, hiển thị sân/giờ/thời lượng/giá gốc/giảm giá/tổng/cọc. | M | Nút Tiếp theo giữ draft, chưa tạo Booking; ô không hợp lệ không chọn được. |
| FR-POR-02 | Khi không còn sân phù hợp, gợi ý tối đa 3 khung giờ gần nhất còn trống. | C | – |
| FR-POR-03 | Online Pending hoặc Confirmed nếu cọc 0; deadline D/H theo R1, chọn cọc quầy hoặc chuyển khoản nếu có config. | M | Hạn cọc không vượt Start; cọc 0 không cần QR. |
| FR-POR-04 | Lịch sử đơn, lọc theo trạng thái, xem chi tiết. Chỉ thấy đơn của mình; đổi ID sang đơn người khác → 404. | M | Test chống IDOR cho mọi route có `{id}`. |
| FR-POR-05 | Tự hủy trước Start, preview hoàn/giữ theo snapshot policy R2. | M | Hiển thị số tiền thật được giữ/hoàn. |
| FR-POR-06 | Đổi lịch sang ngày/giờ khác (UC-21). | S | – |
| FR-POR-07 | Trang điểm thưởng: huy hiệu hạng, % chiết khấu, thanh tiến trình lên hạng, bảng biến động điểm có phân trang. | M | Số liệu khớp `PointTransactions`. |
| FR-POR-08 | Chủ hồ sơ được sửa họ tên, thêm/xác thực/thay đổi email hoặc SĐT theo R6. Đổi định danh yêu cầu xác thực lại, xác minh đích mới và cập nhật SecurityStamp. | M | Đích cũ còn hiệu lực cho đến commit, OTP sai/hết hạn không sửa hồ sơ, không bỏ liên hệ verified cuối. |
| FR-POR-09 | Nhắc cọc: banner trong ứng dụng; email nếu có SMTP. | C | – |
| FR-POR-10 | Giới hạn Online Pending theo MaxPendingPerCustomer, kể cả song song. | S | Đơn vượt giới hạn bị từ chối. |
| FR-POR-11 | Form xác nhận hiển thị branch, sân, ngày/giờ, thời lượng, người liên hệ, số điện thoại bắt buộc, ghi chú, giá/chiết khấu/tổng/cọc, phương thức thanh toán và chính sách hủy/hoàn. | M | Autofill SĐT hồ sơ nếu có và cho sửa. Server tính lại giá, kiểm quyền/sân trống khi xác nhận. |
| FR-POR-12 | Checkbox cập nhật số vào tài khoản luôn hiển thị, mặc định tắt. Khi bật và số chưa verified hoặc khác số verified, yêu cầu SMS OTP ChangePhone gắn với draft; giữ nguyên draft. | M | Tắt: lưu snapshot riêng, không OTP. Số verified không đổi: không OTP. Số thuộc hồ sơ khác hoặc OTP lỗi: không đổi profile. Commit Booking/profile/consume/stamp cùng transaction hoặc rollback hết. |
| FR-POR-13 | Sau xác nhận chuyển sang VietQR/quầy theo R1/R4, rồi hiển thị mã đơn, sân, lịch, liên hệ, tổng/cọc và trạng thái. | M | Bước thanh toán không đổi D/H, PayRef hay máy trạng thái. |

### 4.9. M9 – Hội viên & Khách hàng
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-LOY-01 | Completed ghi Award nếu target >0, một lần; các điều chỉnh theo R2. | M | Lặp không cộng điểm; đơn 0/khách lẻ không Award. |
| FR-LOY-02 | Nâng hạng tức thì cùng giao dịch (BR-16); không tự hạ hạng (A-08). | M | 480 → 520 điểm lên Bạc. |
| FR-LOY-03 | Không cộng điểm Cancelled/NoShow; Completed adjustment delta mục tiêu theo R2. | M | Delta âm/dương đúng ledger, không hạ hạng. |
| FR-LOY-04 | Admin điều chỉnh điểm thủ công (± có lý do, ghi `PointTransaction` và audit). | C | – |
| FR-CUS-01 | Tạo/sửa/tìm khách theo R3; exact phone lookup tối thiểu để đặt liên chi nhánh. | M | Không lộ lịch sử/PII ngoài phạm vi. |
| FR-CUS-02 | Admin soft-delete theo R3, không xóa cứng. | M | Khách inactive không đặt mới, lịch sử còn. |
| FR-CUS-03 | CRUD hồ sơ thường của Admin/Manager/Staff không được ghi đè, xóa hoặc đổi email/SĐT của Customer liên kết User, đặt hay sao chép PhoneVerifiedAt/EmailVerifiedAt, hoặc đổi đích OTP khôi phục. Chỉ chủ tài khoản qua reauthentication và verification mới đổi liên hệ tài khoản. Hồ sơ chưa liên kết vẫn quản lý theo R3 và không cấp định danh đăng nhập. | M | Thử ghi đè, xóa liên hệ, timestamp hoặc đích khôi phục qua CRUD đều bị từ chối. Booking.ContactPhone đã lưu giữ nguyên. |

### 4.10. M10 – Báo cáo & Thống kê
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-RPT-01 | Bộ lọc: khoảng ngày (Hôm nay, 7 ngày, Tháng này, Tháng trước, Tùy chọn ≤ 366 ngày) và chi nhánh (chỉ Admin). | M | Khoảng quá 366 ngày bị từ chối. |
| FR-RPT-02 | 4 thẻ KPI: Tổng doanh thu, Tổng lượt đặt, Tổng giờ chơi, Tỷ lệ lấp đầy bình quân. | M | Khớp script SQL đối soát. |
| FR-RPT-03 | Biểu đồ cột doanh thu theo ngày. | M | – |
| FR-RPT-04 | Biểu đồ so sánh doanh thu và công suất 3 chi nhánh (chỉ Admin). | M | Manager không thấy biểu đồ này. |
| FR-RPT-05 | Biểu đồ tỷ lệ lấp đầy các sân tốt nhất (top 10). | M | – |
| FR-RPT-06 | Top khách hàng theo số lượt đặt và theo doanh thu (loại hồ sơ "Khách lẻ"). | M | – |
| FR-RPT-07 | Manager chỉ branch mình; Staff không có reports. | M | BranchId trái quyền trả 403. |
| FR-RPT-08 | Xuất CSV (bắt buộc) và Excel (tùy chọn) cho từng báo cáo. | M | CSV mở đúng tiếng Việt trong Excel (UTF-8 BOM); chống CSV injection. |
| FR-RPT-09 | Số liệu khớp 100% với truy vấn SQL độc lập. | M | Test đối soát pass. |

### 4.11. M11 – Hệ thống
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-SYS-01 | Audit các hành động nhạy cảm và thất bại theo R5, retention >=12 tháng, lịch sử lifecycle sân/chi nhánh giữ lâu dài. | M | Thành công atomic, thất bại không giả thành công. |
| FR-SYS-02 | Worker hủy Online Pending tại H và Counter/System Pending tại Start theo R1. | M | Hủy trong <=2 phút. |
| FR-SYS-03 | Tác vụ nền đánh dấu `NoShow` (BR-23). | S | – |
| FR-SYS-04 | CLI seed/verify theo môi trường và R5; production migration riêng. | M | Exit khác 0 nếu verify thất bại. |
| FR-SYS-05 | Endpoint sức khỏe `/health/live` và `/health/ready` (kiểm tra DB). | M | Ngắt DB → `ready` trả 503. |
| FR-SYS-06 | Trang lỗi 403/404/500 thân thiện, kèm mã tương quan để tra log; không lộ stack trace ở Production. | M | Production không hiển thị chi tiết ngoại lệ. |

### 4.12. M12 – Thanh toán chuyển khoản tự động
**Mục tiêu**: khách đặt sân online chọn **chuyển khoản ngân hàng**; sau khi chuyển, hệ thống **tự nhận biết tiền đã về** và chuyển đơn sang `Confirmed` mà không cần nhân viên đối chiếu. Tiền đi thẳng vào tài khoản ngân hàng của chủ sân; hệ thống **không giữ tiền, không xử lý thẻ**.

**Mô hình hoạt động (mã QR + thông báo biến động số dư)**
```
 Khách ─▶ chọn "Chuyển khoản ngân hàng" ─▶ AeroZone tạo đơn Pending + mã thanh toán PayRef
      ─▶ trang thanh toán: mã VietQR (đúng số tiền cọc, nội dung = PayRef)
 Khách quét QR bằng app ngân hàng ─▶ chuyển khoản
 Ngân hàng ─▶ nhà cung cấp thông báo (SePay / Casso / payOS …) ─▶ POST webhook ─▶ AeroZone
 AeroZone: xác thực ─▶ lưu giao dịch ─▶ chống trùng ─▶ khớp PayRef ─▶ Payment(Deposit, BankTransfer) ─▶ Confirmed
 Trang của khách tự đổi sang "Đã nhận cọc"; lưới lễ tân cập nhật realtime
```
Cần **một nhà cung cấp dịch vụ thông báo chuyển khoản** (tài khoản ngân hàng của chủ sân phải được liên kết với nhà cung cấp). Phí và điều kiện do nhà cung cấp quy định (D-01). Hệ thống thiết kế theo interface nên đổi nhà cung cấp không ảnh hưởng nghiệp vụ.

| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-BNK-01 | Khi đặt online khách chọn **"Chuyển khoản ngân hàng (tự động xác nhận)"** hoặc **"Thanh toán cọc tại quầy"**. Lựa chọn đầu chỉ hiện khi chi nhánh đã cấu hình tài khoản nhận (FR-BNK-14). | M | Chi nhánh chưa cấu hình → chỉ còn lựa chọn tại quầy. |
| FR-BNK-02 | Mỗi đơn chọn chuyển khoản có **mã `PayRef`** duy nhất: `AZ` + 8 ký tự không dấu, loại ký tự dễ nhầm (I, L, O, U), không chứa thông tin cá nhân. | M | Hai đơn không bao giờ trùng PayRef. |
| FR-BNK-03 | QR động đúng số còn thiếu, snapshot account, PayRef, deadline; chỉ owner còn hạn. | M | Quét fake vectors; app ngân hàng thật ở real gate. |
| FR-BNK-04 | HTTPS, auth trước inbox; lưu mọi thông báo hợp lệ; tiền ra hoặc tài khoản xác định ngoài AeroZone thành Ignored, định danh còn mơ hồ giữ chưa giải quyết (D-17b). | M | Sai auth 401 không ghi BankTransactions. |
| FR-BNK-05 | PayRef duy nhất, định danh BIN/số tài khoản đã xác minh khớp snapshot và D/H hợp lệ theo R4/D-17b; ghi tối đa Final-PaidAmount. | M | Không tự ghi có nếu định danh mơ hồ; Confirm p95 <=10s cho giao dịch đủ điều kiện. |
| FR-BNK-06 | **Idempotent**: mỗi giao dịch của nhà cung cấp chỉ xử lý một lần dù webhook gửi lại hay đối soát chạy trùng. | M | Gửi 20 lần cùng một giao dịch → đúng một `Payment`. |
| FR-BNK-07 | **Chuyển thiếu**: ghi nhận phần đã nhận, đơn vẫn `Pending`, trang khách hiển thị "đã nhận X, còn thiếu Y" và hướng dẫn chuyển bổ sung. | M | Hai lần chuyển cộng dồn đủ cọc → `Confirmed`. |
| FR-BNK-08 | **Chuyển thừa**: ghi nhận tối đa đến `FinalAmount`; phần vượt đánh dấu "Thừa" vào hàng đợi đối soát để hoàn tay. | M | Tổng `Payment` không vượt `FinalAmount`. |
| FR-BNK-09 | Đơn Confirmed/CheckedIn NeedsReview, terminal hoặc quá H LateOrInvalid; không tự ghi Payment. | M | Không hồi sinh, không thu trùng. |
| FR-BNK-10 | Unmatched gán tay Manager/Admin đúng branch/account, chỉ Pending đủ D/H, lý do; không bỏ qua tiền thật chưa xử lý. | M | Không ghi trùng, không hồi sinh. |
| FR-BNK-11 | Đối soát lọc scope/status/date, gán tay, match khoản thu tay theo D-17b hoặc yêu cầu/hoàn tiền theo R2/R4. | M | Manager không thấy branch khác hoặc branch null. |
| FR-BNK-12 | Trang thanh toán của khách **tự cập nhật trạng thái ≤ 5 giây**; xong hiển thị "Đã nhận cọc – đơn đã xác nhận". Lưới lễ tân cập nhật realtime. | M | Chuyển tiền xong, không cần F5 vẫn đổi trạng thái. |
| FR-BNK-13 | Đối soát định kỳ <=5 phút nếu provider có API; fake test nếu bật. | S | Không ghi trùng; UAT-21 real conditional. |
| FR-BNK-14 | Admin cấu hình định danh riêng bằng BIN + số tài khoản chuẩn hóa; chặn đổi khi còn đơn/giao dịch mở hoặc tái sử dụng liên chi nhánh; audit và snapshot theo R3/D-17b. | M | Không thay config gây mất đối soát. |
| FR-BNK-15 | Manager/Admin duyệt rồi xác nhận hoàn thủ công với tham chiếu theo R2; chỉ sinh Payment Refund cho khoản đã vào ledger. | M | Không giảm doanh thu với khoản ngoài ledger. |
| FR-BNK-16 | Thu tay đơn không PayRef và đối soát ManualPaymentId theo R4/D-17b; đơn có PayRef đi qua inbox. | M | Thiếu hoặc sai bằng chứng thì giữ chưa giải quyết. Khi khớp không ghi Payment, PaidAmount hay điểm lần hai. |
| FR-BNK-17 | Cảnh báo: huy hiệu trên menu (và email nếu có SMTP) khi có giao dịch `Unmatched`/`Excess`/"Cần hoàn tiền" quá 30 phút chưa xử lý. | S | – |
| FR-BNK-18 | Thanh toán **nốt** (`Final`) bằng chuyển khoản tự động trên cổng khách hàng. | C | Ngoài v1.0. |

## 5. Đặc tả use case chi tiết

Các use case dưới đây có rủi ro nghiệp vụ cao nhất. Use case CRUD danh mục theo mẫu chung: danh sách → thêm/sửa → tạm dừng, kèm validate và phân quyền ở mục 4.

### UC-01 – Đăng nhập
| Mục | Nội dung |
|---|---|
| Actor | Guest (trở thành Admin/Manager/Staff/Customer) |
| Tiền điều kiện | Tài khoản tồn tại, `IsActive = true`, không bị khóa tạm |
| Luồng chính | 1) Nhập định danh và mật khẩu, hoặc đi UC-36 nếu Customer. 2) Server resolve duy nhất theo R6, kiểm BCrypt/active/lockout. 3) Reset bộ đếm mật khẩu sai khi login local thành công. 4) Tạo cookie từ role/scope nội bộ. 5) Điều hướng đích hợp lệ theo vai trò. |
| Luồng thay thế | Tài khoản bắt buộc đổi mật khẩu → chuyển trang đổi mật khẩu trước. |
| Ngoại lệ | Sai thông tin: tăng bộ đếm, ghi audit, thông báo chung. Sai 5 lần: khóa 15 phút (`AUTH_LOCKED`). Tài khoản ngưng: thông báo chung (không nói "đã bị khóa"). |
| Hậu điều kiện | Cookie phiên `HttpOnly; Secure; SameSite=Lax`. |

### UC-12 – Đặt sân tại quầy
| Mục | Nội dung |
|---|---|
| Actor | Staff (chính), Manager, Admin |
| Tiền điều kiện | Đã đăng nhập; chi nhánh và sân đang hoạt động |
| Luồng chính | 1) Nhấp ô trống trên lưới, khung đặt sân mở, điền sẵn sân/ngày/giờ. 2) Chọn giờ kết thúc. 3) Tìm/tạo nhanh khách. 4) Giá xem trước cập nhật (giá gốc, chiết khấu hạng, cọc). 5) Bấm "Tạo đơn". 6) Server kiểm BR-01..05 trong giao dịch Serializable. 7) Tính giá và cọc, sinh mã `BK…`, tạo đơn `Pending` nếu cọc > 0 hoặc `Confirmed` nếu cọc bằng 0. 8) Ghi audit, phát realtime. 9) Khung chuyển sang chi tiết đơn, hiển thị nút "Thu cọc" khi đơn còn đủ điều kiện. |
| Luồng thay thế | 3a) Khách mới: tạo nhanh. 7a) Khách đưa tiền cọc ngay: chuyển sang UC-16. |
| Ngoại lệ | `BKG_OVERLAP`, `BKG_GAP_30`, ngoài giờ/lệch mốc, thời lượng ngoài [60, 240], giờ quá khứ, `PRC_NOT_COVERED`, `BKG_CONCURRENCY`; hiển thị tiếng Việt, giữ dữ liệu đã nhập. |
| Hậu điều kiện | Đơn tồn tại đúng một bản; ô sân bị chiếm ngay với mọi người dùng. |
| Quy tắc | BR-01..09, 11 |

### UC-13 – Nhận sân nhanh (walk-in)
| Mục | Nội dung |
|---|---|
| Luồng chính | 1) Bấm "Nhận sân nhanh". 2) Hệ thống tính giờ bắt đầu = giờ hiện tại làm tròn xuống 30 phút (BR-05) và liệt kê sân trống đủ thời lượng. 3) Chọn sân, thời lượng, khách (hoặc "Khách lẻ"). 4) Xác nhận → đơn `WalkIn`, `CheckedIn`. |
| Ngoại lệ | Không có sân trống đủ thời lượng; vi phạm Gap Rule (đề xuất kéo dài/rút ngắn 30 phút); ngoài giờ hoạt động. |
| Quy tắc | BR-01..05, 07..09; A-06 |

### UC-14 – Đăng ký lịch cố định 4 tuần
| Mục | Nội dung |
|---|---|
| Luồng chính | 1) Chọn khách, sân, thứ, giờ, ngày bắt đầu. 2) Sinh 4 ngày ứng viên. 3) Mỗi ngày kiểm BR-01..05 độc lập. 4) Tạo `FixedSchedule` + đơn cho tuần hợp lệ (`Fixed`, `Pending` nếu cọc > 0 hoặc `Confirmed` nếu cọc bằng 0). 5) Hiển thị kết quả từng tuần. |
| Luồng thay thế | Cả 4 tuần xung đột → không tạo, báo `FIX_ALL_CONFLICT`. |
| Ngoại lệ | Từ chối chuỗi active chưa qua EndDate theo ngày Việt Nam nếu cùng sân, thứ, cả hai mốc giờ và hai khoảng ngày hiệu lực giao nhau. Khung giờ chỉ giao một phần được xét overlap/gap từng booking. |
| Hậu điều kiện | Toàn bộ trong một giao dịch; chạy lại không sinh trùng. |

### UC-16 – Ghi nhận tiền cọc / duyệt đơn (tại quầy)
| Mục | Nội dung |
|---|---|
| Tiền điều kiện | Pending, đúng chi nhánh, còn hạn theo R1 |
| Luồng chính | Nhập số tiền >0, phương thức, tham chiếu nếu có; kiểm quyền, idempotency, số còn thiếu trong transaction. Payment Deposit; đủ cọc -> Confirmed; audit và invalidate sau commit. |
| Ngoại lệ | Sai trạng thái/hạn/scope, vượt Final, key khác payload -> từ chối. |
| Quy tắc | BR-11/12; R1/R2 |

Thu chuyển khoản tay và ghi sổ khác thời điểm thực nhận tuân theo quyết định bổ sung AZ-016 cho D-17b/R2 trong [DECISIONS.md](DECISIONS.md).

### UC-18 – Thu tiền nốt và hoàn tất
| Mục | Nội dung |
|---|---|
| Tiền điều kiện | CheckedIn, đúng quyền chi nhánh |
| Luồng chính | Thu số còn thiếu >0 nếu cần; net đủ -> Completed, ghi CompletedAt, Award nếu target>0, nâng hạng cùng transaction; không Payment 0. In hóa đơn. |
| Ngoại lệ | Thiếu tiền giữ CheckedIn; lỗi rollback toàn bộ; retry không thu/cộng điểm lặp. |
| Quy tắc | BR-13/15/16; R2 |

### UC-20 – Hủy đơn và hoàn cọc
| Mục | Nội dung |
|---|---|
| Actor | Staff/Manager/Admin theo chi nhánh; Customer own booking |
| Tiền điều kiện | Pending/Confirmed, chưa Start |
| Luồng chính | Preview giữ/hoàn theo R2, xác nhận (nhân viên có lý do); kiểm lại dưới khóa; Cancelled + RefundRequest nếu cần; audit, giải phóng sân. Manager/Admin duyệt, thực trả ngoài hệ thống, xác nhận bằng tham chiếu để ghi ledger. |
| Ngoại lệ | Terminal/CheckedIn hoặc quá Start -> từ chối; Customer ID người khác 404. |
| Quy tắc | BR-14/17/19; R1/R2 |

Staff chỉ yêu cầu phần hoàn bắt buộc còn thiếu hoặc khoản thu thừa trong chi nhánh được phép. Với Pending/Confirmed/CheckedIn, trần là `max(0, PaidAmount - FinalAmount - ReservedRefund)` theo quyết định bổ sung AZ-018 trong [DECISIONS.md](DECISIONS.md). Manager/Admin duyệt, từ chối hoặc xác nhận thực trả đúng phạm vi.

### UC-21 – Đổi lịch chơi (A-11)
| Mục | Nội dung |
|---|---|
| Tiền điều kiện | Single Pending/Confirmed, đủ snapshot FreeCancelHours trước giờ cũ, không có hoàn mở |
| Luồng chính | Chọn khung mới cùng chi nhánh/thời lượng; kiểm quyền, lead, overlap/gap, Pending limit; định giá lại theo R1/R2, giữ mã đơn, PayRef, policy snapshot; cập nhật trạng thái, D/H nếu Online còn thiếu, snapshot giá và yêu cầu hoàn phần dư; audit, invalidate ngày cũ/mới. |
| Ngoại lệ | Fixed/WalkIn, sai scope, quá hạn, xung đột, hoàn mở -> từ chối. |

### UC-24 – Đặt sân trực tuyến
| Mục | Nội dung |
|---|---|
| Actor | Customer |
| Luồng chính | 1) Chọn slot liên tục trên lưới UC-23, xem giá rồi Tiếp theo giữ draft. 2) Điền form, chọn thanh toán, dùng UC-40 nếu cập nhật phone và xác nhận. Server kiểm lại quyền, lịch/giá và tạo đơn trong Serializable. 3) Thanh toán VietQR UC-32 hoặc tại quầy, áp dụng R1/R4. 4) Trang kết quả hiển thị mã đơn, sân/lịch, liên hệ, giá/cọc và trạng thái. |
| Ngoại lệ | Sân vừa bị đặt (quay lại danh sách, làm mới); đã đạt giới hạn Online Pending; hồ sơ bị khóa. |
| Hậu điều kiện | Nếu quá hạn cọc: UC-29 tự hủy. |

### UC-03, UC-36–UC-40 – Đăng ký, liên hệ và cập nhật số khi đặt sân
| UC | Luồng và kết quả | Nhánh từ chối |
|---|---|---|
| UC-03 | Guest nhập họ tên và đăng ký local với email hoặc SĐT, xác nhận mật khẩu, xác thực ít nhất một liên hệ qua UC-37. Commit User/Customer Đồng, 0 điểm. Google đi UC-36. | Trùng liên hệ, challenge lỗi hoặc tạo thất bại thì không tạo tài khoản. |
| UC-36 | Callback Google dùng subject đã xác minh. Identity đã liên kết vào tài khoản Customer hiện có; nếu mới, hoàn tất họ tên và ít nhất một liên hệ đã xác thực rồi commit cùng ExternalLogin. | Callback lỗi, tài khoản không hoạt động, subject trùng hoặc đích thuộc hồ sơ khác; không tự gắn hồ sơ. |
| UC-37 | Guest giữ flow đăng ký. Customer đang đổi định danh xác thực lại, gửi/nhập/resend OTP đúng purpose và đích, chỉ thay giá trị khi commit. | Sai/quá hạn/đã dùng/sai ràng buộc/đạt giới hạn giữ liên hệ cũ. |
| UC-38 | Yêu cầu reset qua liên hệ đã xác thực. Xác minh ResetPassword, nhận mật khẩu và xác nhận hợp lệ, consume và cập nhật stamp cùng transaction. | Phản hồi khởi tạo đồng nhất, mã sai scope không reset. |
| UC-39 | Customer xác thực lại AeroZone rồi chứng minh Google identity trong cùng flow để gắn; khi gỡ phải còn phương thức dùng được. | Subject đã thuộc User khác, thiếu proof, stale flow hoặc gỡ phương thức cuối. |
| UC-40 | Tùy chọn mặc định tắt. Khi bật và cần đổi số, lưu draft, xác thực lại và dùng SMS OTP ChangePhone. Chỉ sau xác nhận đặt sân thành công mới commit số, verified stamp và SecurityStamp. | Số đã thuộc hồ sơ khác, flow sai, OTP lỗi hoặc booking thất bại không sửa hồ sơ. |

### UC-08 – Cấu hình bảng giá
| Mục | Nội dung |
|---|---|
| Luồng chính | 1) Chọn loại ngày. 2) Thêm/sửa/xóa khung giá trong bộ nháp. 3) Huy hiệu BR-10 xanh khi phủ kín 360→1440, không chồng lấn. 4) "Lưu bộ giá". 5) Server kiểm lại, thay thế toàn bộ bộ giá của loại ngày trong một giao dịch, ghi audit cũ/mới. |
| Ngoại lệ | Bộ không hợp lệ: không lưu, liệt kê khoảng hở/chồng lấn. |

### UC-32 – Thanh toán cọc bằng chuyển khoản tự động
| Mục | Nội dung |
|---|---|
| Actor | Customer; Hệ thống; Nhà cung cấp thông báo chuyển khoản (hệ thống ngoài) |
| Tiền điều kiện | Chi nhánh đã cấu hình tài khoản nhận; khách đang đặt online |
| Luồng chính | 1) Khách chọn "Chuyển khoản ngân hàng". 2) Hệ thống hiển thị trang thanh toán (QR, số tiền, nội dung = PayRef, hạn chót). 3) Khách chuyển khoản bằng app ngân hàng. 4) Hệ thống nhận thông báo (UC-33), ghi `Payment(Deposit)`, đơn → `Confirmed`. 5) Trang khách tự cập nhật "Đã nhận cọc". |
| Luồng thay thế | 3a) Chuyển thiếu → vẫn `Pending`, hiển thị số còn thiếu. 3b) Chuyển thừa → phần vượt vào hàng đợi hoàn tiền. 3c) Khách chọn thanh toán tại quầy → UC-16. |
| Ngoại lệ | Quá hạn cọc → UC-29 tự hủy; tiền về muộn → "Cần hoàn tiền" (không hồi sinh đơn). Khách sửa nội dung → `Unmatched`, nhân viên gán tay (UC-34). |
| Hậu điều kiện | Mỗi giao dịch ngân hàng ứng với tối đa một `Payment`. |

### UC-33 – Xử lý thông báo chuyển khoản (Hệ thống)
| Mục | Nội dung |
|---|---|
| Kích hoạt | Provider POST HTTPS |
| Luồng chính | Auth, parse, durable inbox unique; phản hồi thành công theo contract sau commit inbox. Fast path/worker xử lý Received theo R4, ghi Payment/status/audit atomic, notify sau commit. |
| Ngoại lệ | Sai auth 401, parse 400, quá lớn 413, inbox lỗi 5xx; duplicate không ghi lại; nghiệp vụ lỗi đưa đối soát. |

### UC-34 – Đối soát giao dịch ngân hàng (Manager/Admin)
Theo R3/R4: gán tay Unmatched đúng scope/account/hạn, đối soát NeedsReview bằng chứng từ, tạo/duyệt/xác nhận RefundRequest ngoài ledger cho tiền thừa/muộn. Không đóng hàng đợi khi còn tiền thật chưa xử lý; mọi thao tác audit.

### UC-35 – Cấu hình tài khoản nhận tiền (Admin)
Admin cấu hình theo R3/R4/D-17b, kiểm cặp BIN và số tài khoản chuẩn hóa riêng, chặn đổi khi còn đơn/giao dịch mở, audit. Fake demo trước; chuyển nhỏ thật chỉ tại real gate được duyệt.

## 6. Quy tắc nghiệp vụ

### 6.1. Danh mục quy tắc (BR)
| Mã | Quy tắc | Công thức/Điều kiện | Mã lỗi |
|---|---|---|---|
| BR-01 | Giờ hoạt động 06:00–24:00; giờ bắt đầu/kết thúc ở phút `:00` hoặc `:30`, giây = 0 | `06:00 ≤ Start`, `End ≤ 24:00`, `phút ∈ {0,30}` | `BKG_OUTSIDE_HOURS`, `BKG_INVALID_MINUTE` |
| BR-02 | Thời lượng đặt | 60 <= duration <= MaxDurationMinutes (default 240), bội 30 | BKG_DURATION_MIN/MAX |
| BR-03 | Chống trùng lịch trên cùng sân (bỏ qua đơn `Cancelled`) | `Start < e.End ∧ e.Start < End` | `BKG_OVERLAP` |
| BR-04 | Gap Rule: không để khoảng trống **đúng 30 phút** giữa các đơn, hoặc giữa đơn với 06:00/24:00 | Xem 6.3 | `BKG_GAP_30` |
| BR-05 | Không đặt lùi quá khứ; walk-in làm tròn xuống mốc 30′ | Đặt trước: `Start ≥ bây giờ`. Walk-in: `Start = ⌊bây giờ / 30′⌋ × 30′` | `BKG_PAST` |
| BR-06 | Giao dịch đặt sân cô lập Serializable, không để hai người cùng chiếm một ô; đổi trạng thái đơn dùng khóa lạc quan | Xem SDS mục 9 | `BKG_CONCURRENCY` |
| BR-07 | Giá block 30 phút | Original=Round(sum PricePerHour/2,0,AwayFromZero) | PRC_NOT_COVERED |
| BR-08 | Loại ngày | T2–T6 = Weekday; T7–CN = Weekend (theo ngày của `Start`) | – |
| BR-09 | Chiết khấu | Final=Round(Original*(1-discount/100),0,AwayFromZero) | – |
| BR-10 | Bảng giá cùng loại ngày không chồng lấn và phủ kín 360→1440 | Sắp theo `StartMinute`: `r[0].Start=360`, `r[i].Start = r[i−1].End`, `r[last].End=1440` | `PRC_NOT_COVERED`, `PRC_OVERLAP` |
| BR-11 | Cọc theo tỷ lệ snapshot (default 30%) | Deposit=min(Final,ceil(Final*p/100/1000)*1000) | – |
| BR-12 | Thu tiền mặt/chuyển khoản, cọc đủ hoặc 0 xác nhận | PaidAmount trừ hoàn mở >= DepositAmount | PAY_EXCEEDS, PAY_INVALID_STATE |
| BR-13 | Hoàn tất CheckedIn khi đủ net | PaidAmount trừ hoàn mở >= FinalAmount; không Payment 0 | – |
| BR-14 | Hủy tự nguyện trước ngưỡng snapshot hoàn toàn bộ; muộn giữ tối đa cọc | R2, chỉ RefundRequest trước thực trả | BKG_INVALID_STATE |
| BR-15 | Điểm khi Completed | floor(min(PaidAmount,FinalAmount)/10000), khách lẻ 0 | – |
| BR-16 | Tự nâng hạng trong cùng giao dịch | Hạng cao nhất có `MinPoints ≤ TotalPoints` (không hạ – A-08) | – |
| BR-17 | Điều chỉnh điểm ròng | delta=target-sum ledger booking; chỉ ghi delta khác 0, TotalPoints>=0 | – |
| BR-18 | Lịch cố định sinh 4 tuần, mỗi tuần kiểm BR-01..05 | – | `FIX_ALL_CONFLICT` |
| BR-19 | Hủy lịch fixed đang active và chỉ hủy đơn con Pending/Confirmed khi now < Start. Nếu không có đơn đủ điều kiện, deactivate với CancelledCount = 0, ghi audit/receipt, giữ nguyên các đơn và không phát sinh yêu cầu hoàn. | – | – |
| BR-20 | Email và SĐT chuẩn hóa duy nhất kể cả soft-delete | Filtered unique từng cột có giá trị. Có thể chỉ có một liên hệ; khách lẻ không có liên hệ. | CUS_PHONE_DUP / CUS_CONTACT_DUP |
| BR-21 | Xóa mềm khách hàng | `IsActive = false`, cấm `DELETE` | – |
| BR-22 | Hạn cọc Online Pending | now>=H hủy, hoàn toàn bộ; Counter/System Pending hủy tại Start theo R1 | – |
| BR-23 | NoShow Confirmed chưa check-in | now>Start+snapshot grace hoặc now>=End; giữ tối đa cọc, hoàn dư | – |
| BR-24 | Ghi nhận chuyển khoản tự động cho đơn online theo PayRef; số tiền và đơn **chỉ lấy từ thông báo đã xác thực** của nhà cung cấp | Bảng quyết định 6.4 | – |
| BR-25 | Định danh đăng nhập phân giải duy nhất và liên kết hai phía | R6; giữ tối thiểu một phương thức; không nhận vai trò vận hành qua Google | AUTH_INVALID |
| BR-26 | OTP scope, single-use, expiry, attempts, resend và giới hạn tích lũy | R6; 15 phút, 30 giây, 5 lần sai/challenge và 5 suất/giờ | AUTH_OTP_INVALID / AUTH_OTP_LIMIT |
| BR-27 | Đổi liên hệ có proof đích mới, cập nhật stamp khi commit | R6; không ghi đè trước verify, duy trì liên hệ verified cuối | CUS_CONTACT_DUP |
| BR-28 | Preview/draft không giữ sân, xác nhận tính lại server-side | R7 và R1 | BKG_OVERLAP |
| BR-29 | Snapshot liên hệ, cập nhật phone tài khoản cùng Booking | R7; phone online bắt buộc, checkbox tắt không OTP | BKG_CONTACT_REQUIRED |

### 6.2. Máy trạng thái của đơn
| Từ | Sang | Điều kiện |
|---|---|---|
| Mới | Pending | Single/Fixed, cọc >0 |
| Mới | Confirmed | Single/Fixed, cọc 0 |
| Mới | CheckedIn | WalkIn hợp lệ |
| Pending | Confirmed | Net đủ cọc, còn hạn |
| Pending | Cancelled | Hủy tự nguyện trước Start hoặc worker hết hạn |
| Confirmed | Pending | Đổi lịch Single thiếu cọc |
| Confirmed | CheckedIn | Cửa sổ check-in R1 |
| Confirmed | Cancelled | Hủy trước Start |
| Confirmed | NoShow | Quá grace hoặc End |
| CheckedIn | Completed | Net đủ Final |
Mọi chuyển khác bị cấm; terminal không hồi sinh. Đổi lịch có thể giữ nguyên trạng thái; các điều kiện/actor/side effects tại DECISIONS R1–R2. Không ghi Payment 0.

### 6.3. Ví dụ tính toán chuẩn (dùng làm test nghiệm thu)
**Ví dụ giá** (đơn giá minh họa: ngày thường 06:00–17:00 là 80.000 ₫/giờ; 17:00–21:00 là 120.000 ₫/giờ). Khách hạng Vàng (10%) đặt thứ Tư 16:30–18:30:

| Block | Đơn giá/giờ | Tiền block |
|---|---|---|
| 16:30–17:00 | 80.000 | 40.000 |
| 17:00–17:30 | 120.000 | 60.000 |
| 17:30–18:00 | 120.000 | 60.000 |
| 18:00–18:30 | 120.000 | 60.000 |
| **Original** | | **220.000** |
| Chiết khấu 10% | | −22.000 |
| **Final** | | **198.000** |
| Cọc = ⌈198.000 × 30% / 1000⌉ × 1000 = ⌈59,4⌉ × 1000 | | **60.000** |

**Ví dụ Gap Rule** (sân đã có đơn 08:00–09:00 và 11:00–12:00):
| Đơn mới | Trống trước | Trống sau | Kết luận |
|---|---|---|---|
| 09:00–10:00 | 0′ | 60′ | Hợp lệ |
| 09:30–10:30 | 30′ | 30′ | **Vi phạm** |
| 09:00–10:30 | 0′ | 30′ | **Vi phạm** |
| 09:30–11:00 | 30′ | 0′ | **Vi phạm** |
| 10:00–11:00 | 60′ | 0′ | Hợp lệ |
| 06:30–07:30 (mở cửa 06:00) | 30′ | 30′ | **Vi phạm** |

**Thuật toán**: `prevEnd` = giờ kết thúc lớn nhất của đơn đang hoạt động có `End ≤ Start` (hoặc 06:00); `nextStart` = giờ bắt đầu nhỏ nhất có `Start ≥ End` (hoặc 24:00). Vi phạm khi `Start − prevEnd = 30′` hoặc `nextStart − End = 30′`.

**Ví dụ điểm/hạng**: khách 480 điểm, thực trả 250.000 ₫ → 25 điểm → 505 → đủ ngưỡng 500 → lên Bạc trong cùng giao dịch.

### 6.4. BR-24 – Bảng quyết định ghi nhận chuyển khoản tự động
| Tình huống | Kết quả |
|---|---|
| Pending đúng account/PayRef/D/H, đủ cọc | Matched, Confirmed; credit=min(amount,Final-PaidAmount) |
| Pending hợp lệ, thiếu cọc | Partial, giữ Pending |
| Pending hợp lệ, dư vượt Final | Excess, chỉ credit đến Final, hoàn phần ngoài ledger |
| Confirmed/CheckedIn | NeedsReview, không thu tự động |
| Terminal hoặc hết hạn | LateOrInvalid, không hồi sinh, hoàn ngoài ledger |
| Sai/multiple PayRef hoặc khác branch/account snapshot | Unmatched |
| Tiền ra hoặc xác định tài khoản ngoài AeroZone | Ignored, vẫn lưu inbox |
| Chưa xác minh được BIN hoặc định danh tài khoản còn mơ hồ | Giữ chưa giải quyết, không tự credit hoặc đối soát khoản thu tay (D-17b) |
| Duplicate cùng payload | Trả thành công provider, không đổi trạng thái/ledger |
Chi tiết R4, including gán tay, trạng thái Received và Resolved.

## 7. Yêu cầu dữ liệu

### 7.1. Ràng buộc toàn vẹn bắt buộc
| Mã | Ràng buộc |
|---|---|
| DC-01 | `Users.Username` duy nhất (không phân biệt hoa thường). `BranchId` bắt buộc với Manager/Staff, `NULL` với Admin/Customer (CHECK). |
| DC-02 | `Courts`: `UNIQUE(BranchId, Name)`. |
| DC-03 | PhoneNumber, Email và UserId unique khi khác NULL; khách lẻ singleton. Hồ sơ có UserId cần ít nhất một verified contact; verified timestamp phải có đích tương ứng. |
| DC-04 | PriceRules: 360<=StartMinute<EndMinute<=1440, bội 30, giá >=0; coverage bằng service. |
| DC-05 | `Bookings.BookingCode` duy nhất; `EndTime > StartTime`; `FinalAmount ≥ 0`, `0 ≤ DepositAmount ≤ FinalAmount`, `PaidAmount ≥ 0`; `PayRef` duy nhất khi khác NULL. |
| DC-06 | `Status`, `BookingType`, `Channel`, `PaymentMethod`, `PaymentType`, `DayType`, `Role` chỉ nhận giá trị thuộc tập định nghĩa. |
| DC-07 | `Payments`: chỉ thêm; `Amount > 0`; `Refund` không vượt số tiền đã thu chưa hoàn; hoàn tiền chưa ghi nhận vào booking không tạo Payment. Snapshot BIN/số tài khoản bắt buộc cho BankTransfer và cả hai NULL cho Cash (D-17b). |
| DC-08 | Một Award mỗi BookingId (filtered unique Kind=Award); adjustment có khóa riêng, delta âm/dương; Points!=0. |
| DC-09 | Không hard-delete nghiệp vụ; app account không DDL/DELETE bảng nghiệp vụ; Payments/PointTransactions/AuditLogs append-only (retention được quản lý riêng). |
| DC-10 | Mọi khóa ngoại dùng `ON DELETE NO ACTION`. |
| DC-11 | Unique Provider+ProviderTxnId; inbox durable trước xử lý; duplicate không ghi đè. BIN có thể NULL; đối soát tay và tự động dùng hai quan hệ riêng theo D-17b. |
| DC-12 | PasswordHash nullable chỉ cho Customer; vai trò vận hành có hash. ExternalLogins unique theo Provider+Subject và UserId+Provider. Có phương thức đăng nhập khả dụng là bất biến liên bảng do service. |
| DC-13 | VerificationChallenges có rowversion, binding, thời gian/attempt/terminal CHECK, filtered unique cho flow còn mở và index cửa sổ gửi. Atomic consume và quota là service/transaction. |
| DC-14 | Booking có ContactName và ContactPhone snapshot; Online bắt buộc phone. Phone nếu có theo form chuẩn; snapshot không đổi theo profile. |
| DC-15 | Đổi liên hệ đã xác thực, reset và link thực thi theo ownership và SecurityStamp. Với UC-40, consume/chuyển định danh/tạo Booking cùng transaction. |

### 7.2. Thực thể và dữ liệu vận hành web
19 bảng, cột, nullability, PK/FK, index, CHECK, enum và settings được định nghĩa duy nhất tại [DATABASE_DESIGN.md](DATABASE_DESIGN.md). Các nhóm chính: booking policy/account/price revision; payment ledger và refund obligation; bank inbox + manual reconciliation; point ledger; audit lifecycle/receipt idempotency; user security stamp, verified contacts, ExternalLogins và VerificationChallenges; DataProtection keys. Request key/hash lưu audit receipt, không là cột Payments.IdempotencyKey. Không thêm bảng slot riêng.

### 7.3. Lưu trữ, sao lưu, bảo vệ dữ liệu
- **Quy mô seed**: ≈ 18 sân × 18 giờ/ngày; dưới 150.000 đơn/năm. SQL Server Express đủ dùng; khuyến nghị bản Standard khi chạy thật 3 chi nhánh.
- **Lưu giữ**: giao dịch tài chính, giao dịch ngân hàng và audit log ≥ 12 tháng (đối chiếu quy định kế toán hiện hành).
- **Dữ liệu cá nhân** (họ tên, SĐT, email): thu thập mức cần thiết; ẩn danh hóa thay vì xóa cứng để không phá chứng từ.
- **Sao lưu**: full hằng ngày, log giao dịch mỗi 15 phút; kiểm thử khôi phục mỗi quý.

## 8. Yêu cầu giao diện ngoài

### 8.1. Danh mục màn hình
| Màn hình | Đường dẫn | Vai trò | Ghi chú |
|---|---|---|---|
| Trang chủ, chi nhánh | `/` | Guest, tất cả | Công khai |
| Bảng giá công khai | `/prices` | Guest, tất cả | Công khai |
| Đăng nhập / Đăng ký / Khôi phục | `/account/login`, `/account/register`, `/account/recovery` | Guest | Google cho Customer; chọn Email/SMS và resend/expiry. |
| Đổi mật khẩu, hồ sơ | `/account/password`, `/account/profile` | Đã đăng nhập | – |
| Lịch sân | `/ops/schedule` | Admin, Manager, Staff | Màn hình chính của lễ tân |
| Danh sách đơn / chi tiết | `/ops/bookings`, `/ops/bookings/{id}` | Admin, Manager, Staff | Theo chi nhánh |
| Lịch cố định | `/ops/fixed-schedules` | Admin, Manager, Staff | – |
| Khách hàng | `/ops/customers` | Admin, Manager, Staff | – |
| Hóa đơn in | `/ops/invoices/{bookingId}` | Admin, Manager, Staff | CSS in A5/80 mm |
| Chi nhánh (kèm tài khoản nhận) | `/manage/branches` | Admin | – |
| Sân đấu | `/manage/courts` | Admin, Manager | Manager theo chi nhánh |
| Nhân sự | `/manage/users` | Admin, Manager | Manager chỉ thấy Staff |
| Bảng giá | `/manage/price-rules` | Admin | Huy hiệu BR-10 |
| Hạng thẻ, Tham số hệ thống | `/manage/tiers`, `/manage/settings` | Admin | – |
| Đối soát chuyển khoản | `/manage/bank-transactions` | Admin, Manager | Manager theo chi nhánh |
| Nhật ký hoạt động | `/manage/audit-logs` | Admin | – |
| Báo cáo | `/reports` | Admin, Manager | – |
| Lưới trống / Form / Thanh toán / Kết quả | `/portal/search`, `/portal/booking/confirm`, chi tiết đơn | Customer | Các bước UC-24/40; form mobile giữ draft qua OTP. |
| Đơn của tôi / Thanh toán | `/portal/bookings`, `/portal/bookings/{id}` (+ `/qr.png`, `/payment-status`) | Customer | Chống IDOR |
| Điểm thưởng | `/portal/loyalty` | Customer | – |
| Webhook ngân hàng | `/webhooks/bank/{provider}` | Nhà cung cấp (khóa API) | Không dùng cookie |
| Lỗi | `/error/403`, `/error/404`, `/error/500` | Tất cả | Có mã tương quan |

### 8.2. Quy chuẩn trải nghiệm
- Thao tác thường xuyên của lễ tân (đặt sân, thu cọc, check-in) ≤ 3 lần nhấp từ lưới lịch.
- Hành động phá hủy hoặc liên quan tiền có hộp xác nhận nêu rõ **số tiền và hệ quả**.
- Nút gửi dữ liệu có trạng thái đang xử lý và bị vô hiệu sau khi bấm.
- Lỗi hiển thị tiếng Việt ngay tại trường liên quan, giữ nguyên dữ liệu đã nhập; không dùng `alert()` của trình duyệt.
- Thông báo dạng toast, tự ẩn sau 5 giây, đọc được bằng trình đọc màn hình (`aria-live`).
- Định dạng: tiền `1.234.000 ₫`, ngày `dd/MM/yyyy`, giờ 24 giờ, tuần bắt đầu từ Thứ Hai.

### 8.3. Giao diện phần mềm và truyền thông
| Thành phần | Yêu cầu |
|---|---|
| SQL Server | `Microsoft.Data.SqlClient`; tài khoản ứng dụng quyền tối thiểu (không DDL ở Production) |
| Nhà cung cấp thông báo chuyển khoản | Gọi webhook HTTPS tới hệ thống; (tùy chọn) hệ thống gọi API liệt kê giao dịch để đối soát |
| Google OIDC, Email/SMS OTP | Adapter riêng, fake Dev/test và real gate AZ-029; SMTP nhắc cọc/cảnh báo vẫn tùy chọn. |
| Máy in | Gián tiếp qua hộp thoại in của trình duyệt |
| Giao thức | HTTPS (TLS ≥ 1.2); WebSocket (SignalR) kèm tự dự phòng long polling |

## 9. Yêu cầu phi chức năng

### 9.1. Hiệu năng
| ID | Yêu cầu | Chỉ tiêu đo |
|---|---|---|
| NFR-PERF-01 | Tải trang thông thường | TTFB p95 ≤ 800 ms với 50 người dùng đồng thời |
| NFR-PERF-02 | API lịch sân (1 chi nhánh, 1 ngày) | p95 ≤ 300 ms |
| NFR-PERF-03 | Tạo đơn (gồm giao dịch Serializable) | p95 ≤ 700 ms ở 50 yêu cầu/giây |
| NFR-PERF-04 | API xem trước giá | p95 ≤ 150 ms |
| NFR-PERF-05 | Báo cáo 366 ngày, 3 chi nhánh | ≤ 3 giây |
| NFR-PERF-06 | Không có truy vấn N+1 ở lịch, danh sách đơn, báo cáo | ≤ 10 truy vấn/request, kiểm bằng test tự động |

### 9.2. Độ tin cậy và sẵn sàng
| ID | Yêu cầu |
|---|---|
| NFR-REL-01 | Sẵn sàng 99,5%/tháng trong khung 06:00–24:00 (không tính bảo trì báo trước). |
| NFR-REL-02 | RPO ≤ 15 phút, RTO ≤ 2 giờ; kiểm thử khôi phục mỗi quý. |
| NFR-REL-03 | **Không bao giờ đặt trùng một ô sân**: 1.000 yêu cầu đồng thời vào cùng ô → đúng 1 thành công, 0 đơn chồng lấn trong DB. |
| NFR-REL-04 | Giao dịch tài chính và đổi trạng thái là nguyên tử; mất điện giữa chừng không để trạng thái nửa vời. |
| NFR-REL-05 | Tác vụ nền chịu được khởi động lại, không xử lý một đơn/giao dịch hai lần (idempotent). |

### 9.3. Bảo mật (đối chiếu OWASP ASVS L2 / Top 10)
| ID | Yêu cầu | Nhóm rủi ro |
|---|---|---|
| NFR-SEC-01 | Phân quyền kiểm ở server cho **mọi** endpoint (mặc định từ chối; công khai phải khai báo rõ). | A01 |
| NFR-SEC-02 | Chống IDOR: mọi truy vấn theo `{id}` ràng buộc theo chủ sở hữu/chi nhánh; sai quyền trả 404 (khách) hoặc 403 (nhân viên). | A01 |
| NFR-SEC-03 | Cookie `HttpOnly`, `Secure`, `SameSite=Lax`, tiền tố `__Host-`; hết hạn trượt; vô hiệu khi đổi mật khẩu/khóa tài khoản. | A07 |
| NFR-SEC-04 | Token chống CSRF cho mọi `POST/PUT/DELETE` có dùng cookie (kể cả AJAX). Webhook không dùng cookie nên xác thực bằng khóa/chữ ký. | A01 |
| NFR-SEC-05 | Mã hóa đầu ra mặc định của Razor; cấm `Html.Raw` với dữ liệu người dùng; CSP chặn script ngoài danh sách cho phép. | A03 |
| NFR-SEC-06 | Truy vấn tham số hóa; cấm nối chuỗi SQL. | A03 |
| NFR-SEC-07 | Login 10 lần/phút/IP, đăng ký 5 lần/giờ/IP, đặt sân 30 lần/phút/người dùng; webhook có nhóm riêng. OTP có giới hạn IP/tài khoản và cửa sổ gửi theo R6. | A07, A04 |
| NFR-SEC-08 | Tiêu đề bảo mật: HSTS, `X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`, `frame-ancestors 'none'`. | A05 |
| NFR-SEC-09 | Bí mật (chuỗi kết nối, khóa webhook, mật khẩu SMTP, Google client secret, OTP HMAC keys, Email/SMS credentials) nằm ngoài mã nguồn: biến môi trường/User Secrets/kho khóa. | A02, A05 |
| NFR-SEC-10 | Không dùng mật khẩu mặc định ở Production; dữ liệu mẫu và mật khẩu `123456` chỉ nạp ở Development/Staging. | A07 |
| NFR-SEC-11 | Không ghi log mật khẩu, OTP, OAuth token, HMAC/khóa webhook; che bớt SĐT/email và nội dung chuyển khoản. | A09 |
| NFR-SEC-12 | Thông báo lỗi không lộ chi tiết nội bộ; mã tương quan để tra log. | A05 |
| NFR-SEC-13 | Quét lỗ hổng phụ thuộc định kỳ, ghim phiên bản thư viện JS, tự host thư viện giao diện. | A06 |
| NFR-SEC-14 | Audit mọi hành động nhạy cảm (FR-SYS-01). | A09 |

### 9.4. Thanh toán chuyển khoản (NFR-PAY)
| ID | Yêu cầu |
|---|---|
| NFR-PAY-01 | Endpoint webhook công khai qua HTTPS, phản hồi ≤ 3 giây; giới hạn kích thước nội dung (64 KB) và tần suất theo IP. |
| NFR-PAY-02 | Xác thực bằng khóa/chữ ký của nhà cung cấp, so sánh thời gian hằng định; khóa lưu ngoài mã nguồn và **xoay được** (chấp nhận hai khóa cùng lúc khi đổi). |
| NFR-PAY-03 | **Không mất giao dịch**: mọi thông báo hợp lệ được lưu vào CSDL trước khi xử lý; giao dịch xử lý dở được quét lại tự động. |
| NFR-PAY-04 | Từ lúc nhận webhook đến lúc đơn `Confirmed` ≤ 10 giây (p95). |
| NFR-PAY-05 | Không lưu thông tin thẻ; không giữ tiền; nội dung chuyển khoản mã hóa HTML khi hiển thị và che bớt trong log. |
| NFR-PAY-06 | Kiểm thử bằng môi trường thử của nhà cung cấp và **giao dịch thật số tiền nhỏ** trước khi bật cho khách. |

### 9.5. Khả dụng, tương thích, bảo trì
| ID | Yêu cầu |
|---|---|
| NFR-USA-01 | Lưới lịch dùng được bằng bàn phím (Tab, Enter, mũi tên) và đạt tương phản màu WCAG 2.1 AA. |
| NFR-USA-02 | Cổng khách hàng tối ưu di động: không cuộn ngang, vùng chạm ≥ 44 px, đặt sân + chuyển khoản ≤ 5 bước. |
| NFR-COM-01 | Hoạt động đúng trên các trình duyệt ở mục 2.5; không phụ thuộc plugin. |
| NFR-LOC-01 | Toàn bộ văn bản giao diện nằm trong file resource (`.resx`); mặc định `vi-VN`. |
| NFR-LOC-02 | Mọi thời gian theo múi giờ Asia/Ho_Chi_Minh qua một dịch vụ đồng hồ duy nhất (A-01); không gọi `DateTime.Now` rải rác. |
| NFR-MNT-01 | Bộ test nghiệp vụ theo RTM xanh (test thực tế theo RTM); thêm test tích hợp, bảo mật, đồng thời. |
| NFR-MNT-02 | Độ phủ dòng tầng Application ≥ 85%; mỗi BR có ít nhất một test dương và một test âm. |
| NFR-MNT-03 | Kiến trúc phân tầng kiểm bằng test tự động: Domain/Application không tham chiếu ASP.NET Core hay EF Core. Infrastructure chỉ có ngoại lệ lưu khóa EF Data Protection hẹp theo D-17a; controller không dùng DbContext. |
| NFR-MNT-04 | CI chạy build + test + quét lỗ hổng cho mỗi pull request; không merge khi đỏ. |
| NFR-MNT-05 | Có tài liệu vận hành: cài đặt, cấu hình, cấu hình nhà cung cấp thanh toán, sao lưu/khôi phục, xử lý sự cố. |
| NFR-MNT-06 | Log có cấu trúc (JSON) kèm `CorrelationId`, `UserId`, `BranchId`. |

## 10. Ma trận phân quyền (RBAC)
**Ba lớp bảo vệ** phải cùng có: (1) ẩn mục menu/nút; (2) thuộc tính phân quyền trên controller/endpoint; (3) kiểm tra lại ở tầng service (`ForbiddenException`). Lớp (2) và (3) bắt buộc; lớp (1) chỉ để trải nghiệm.

| STT | Chức năng | Admin | Manager | Staff | Customer | Phạm vi dữ liệu |
|:-:|---|:-:|:-:|:-:|:-:|---|
| 1 | Quản lý chi nhánh | ✔ | ✖ | ✖ | ✖ | Toàn hệ thống |
| 2 | Quản lý sân | ✔ | ✔ | ✖ | ✖ | Manager: chi nhánh mình |
| 3 | Quản lý nhân sự | ✔ | ✔ (chỉ Staff) | ✖ | ✖ | Manager: chi nhánh mình |
| 4 | Bảng giá (BR-10) | ✔ | ✖ | ✖ | ✖ | Toàn hệ thống |
| 5 | Hạng thẻ | ✔ | ✖ | ✖ | ✖ | Toàn hệ thống |
| 6 | Xem lịch sân | ✔ | ✔ | ✔ | ✖ | Manager/Staff: chi nhánh mình |
| 7 | Đặt sân tại quầy | ✔ | ✔ | ✔ | ✖ | Theo chi nhánh |
| 8 | Nhận sân nhanh | ✔ | ✔ | ✔ | ✖ | Theo chi nhánh |
| 9 | Lịch cố định | ✔ | ✔ | ✔ | ✖ | Theo chi nhánh |
| 10 | Duyệt cọc, check-in, hoàn tất | ✔ | ✔ | ✔ | ✖ | Theo chi nhánh |
| 11 | Thu tiền, in hóa đơn | ✔ | ✔ | ✔ | ✖ | Theo chi nhánh |
| 12 | Hủy / yêu cầu hoàn | ✔ | ✔ | ✔ | ✔ (đơn của mình) | Duyệt/xác nhận hoàn chỉ Manager/Admin theo R3 |
| 13 | Cổng khách hàng (đặt online, chuyển khoản, điểm) | ✖ | ✖ | ✖ | ✔ | Dữ liệu của chính mình |
| 14 | Báo cáo | ✔ | ✔ | ✖ | ✖ | Manager: chi nhánh mình |
| 15 | Cấu hình tham số hệ thống | ✔ | ✖ | ✖ | ✖ | Toàn hệ thống |
| 16 | Nhật ký hoạt động | ✔ | ✖ | ✖ | ✖ | Toàn hệ thống |
| 17 | Quản lý hồ sơ khách hàng | ✔ | ✔ | ✔ | Chỉ hồ sơ mình | Theo R3/FR-CUS-03; soft-delete chỉ Admin. CRUD thường không sửa liên hệ tài khoản. |
| 18 | Đối soát giao dịch ngân hàng | ✔ | ✔ | ✖ | ✖ | Manager: chi nhánh mình |
| 19 | Cấu hình tài khoản nhận tiền | ✔ | ✖ | ✖ | ✖ | Toàn hệ thống |
| 20 | Google login, liên kết/gỡ phương thức, thay liên hệ verified | ✖ | ✖ | ✖ | ✔ | Customer chỉ thao tác tài khoản mình; Guest chỉ khởi tạo luồng có ràng buộc phiên. |
| 21 | Xác thực OTP và cập nhật phone từ Booking | ✖ | ✖ | ✖ | ✔ | Chỉ Customer chủ draft; mã không cấp quyền ngoài purpose. |

Quy tắc chung: Manager không tạo/sửa/khóa Admin hoặc Manager khác; không ai tự nâng quyền cho mình; mọi từ chối quyền được ghi audit.

## 11. Ma trận truy vết yêu cầu (RTM)

| Phạm vi AZ-020 | Yêu cầu | Kiểm thử |
|---|---|---|
| Worker quá hạn và NoShow, ledger, khả năng khởi động lại | UC-29/30, BR-22/23, FR-SYS-02/03, FR-LIF-06, R1/R2/R3, NFR-REL-04/05, phần UAT-04/22 | `HardDeadlineStartAndGraceBoundariesAreDistinct`, `OnlineHardExpiryReleasesSlotAndCreatesOnlyMissingRefund`, `OnlineStoredGraceExpiresAtHAndNoShowAtEnd`, `FixedExpiryAndNoShowKeepParentAndHistoricalPayments`, `WorkerSerializesAgainstLifecycleAtSqlLock`, `WorkerSerializesAgainstCancellationAtSqlLock`, `WorkerRollbackAndLostCommitAreSafeAndPublishOnce`, `WorkerCancellationBeforeAndAfterCommitPreservesAtomicEffects`, `WorkerStartupHonorsConfigurationAndRestartDoesNotRepeat`, `WorkerDrainsMoreThanOneBatchAtStartupPastMalformedCandidate`. |
| SignalR, quyền chi nhánh và khôi phục kết nối | FR-SCH-08, phần realtime của UAT-01/02 | `MvcHostUsesPatchedSharedSignalRAssemblies`, `HubRevalidatesScopeSwitchesBranchesAndIsolatesSignals`, `schedule-live.test.mjs`, Chrome HTTPS qua `ProjectsCommittedDayAndContactFinancialSnapshots` với `AEROZONE_SCHEDULE_BROWSER=1` hoặc `AEROZONE_WORKER_BROWSER=1`. |
| Audit Admin và bảo trì OTP | UC-31, FR-SYS-01 và Audit UI, R5, FR-AUTH-14…17, BR-26/27, DB §2.19 | `AuditUiFiltersPagesAndRedactsBigintDetails`, `DedicatedPrincipalClosesLeasesAndRetainsLatestTimestamp`, `OtpCleanupDuringProviderCallbackPreservesIssuedCodeAndQuota`, `OtpCleanupSerializesWithResendAndConsumeOnSqlLocks`, các ca quota hiện hành AZ-007. |

| Phạm vi AZ-019 | Yêu cầu | Kiểm thử |
|---|---|---|
| Nhận sân nhanh, khách thường và khách lẻ | UC-13, FR-BKG-06, BR-03/04/05/07–11, phần nhận sân/liên hệ của UAT-38 | `WalkInCreatesCheckedInAndReplaysAfterTimeMoves`, `WalkInAnonymousSingletonHasNoDiscountOrPoints`, `WalkInChecksElapsedOccupancyAndFreshTimeAfterSequenceWait`. |
| Sinh bốn tuần, kết quả từng tuần, chống trùng | UC-14, FR-FIX-01/02/04, BR-18, UAT-09, phần Fixed của UAT-29 | `FourWeeksCrossYearAndMidnight`, `FixedGenerationPersistsOriginalPartialOutcomeAndRejectsDuplicateChain`, `FixedAllConflictDoesNotAllocateScheduleSequenceOrReceipt`, `FixedConcurrentKeysAndPartiallyOverlappingTimeUseActualOccupancy`, `FixedGenerationAndCounterCreateContendOnCourt`, `FixedBatchRollsBackAtEveryWriteBoundary`. |
| Hủy lịch và nghĩa vụ hoàn | UC-15, FR-FIX-03, BR-14/19, R2/R3 | `FixedBatchRecoversTrueCommitAndZeroEligibleCancellationPreservesHistory`, `FixedCancellationRechecksCutoffCreatesObligationAndRollsBack`, `FixedCancellationSerializesWithChildMutation`, `FixedCancellationRollsBackParentChildrenAndReceipt`, `RecurringHttpEnforcesScopeCsrfAndReadsFixedCancellationPreview`. |
| Nhóm yêu cầu | Chức năng | Thiết kế (SDS) | Kiểm thử chính |
|---|---|---|---|
| Xác thực, tài khoản, OTP | FR-AUTH-01…17, UC-03/04/36–39, BR-25–27, DC-12/13/15, UAT-31…35 | SDS 7.1, 8.1–8.4, 8.9, 15 | `AuthenticationSqlTests`, `AuthenticationBoundaryTests`, `GoogleOidcTests`, `AccountLifecycleSqlTests`, `AccountLifecyclePolicyTests`, `OtpCryptographyTests`, `SqlServerModelTests` |
| Chi nhánh, sân | FR-BC-01…06, FR-BNK-14, UC-05/06/35 | SDS 5, 6.4, 7.1 | `ManagementSqlTests` (lifecycle, ownership, pagination, scope) |
| Nhân sự | FR-USR-01…06, FR-AUTH-03/04/09, UC-07 | SDS 6.4, 8.4 | `ManagementSqlTests`, `AuthenticationSqlTests` (scope, reset, unlock, SQL permissions) |
| Hạng thành viên, cấu hình | FR-TIER-01/02, FR-SET-01/02, UC-09/10 | SDS 6.3, 6.7, 7.5 | AZ-009: `CustomerConfigurationSqlTests.TierAndSettingsWritesUseScopedPermissionsVersionsAndCurrentLoginPolicy`, `CustomerConfigurationSqlTests.InFlightPreviewCannotPublishStaleSettingsAfterSave`, `SystemSettingRulesTests`. Tính giá/hạng theo điểm thuộc AZ-010/011/017. |
| Quản lý và công bố bảng giá | FR-PRC-01…05, FR-SYS-01, BR-10, UC-08, DC-04/09/10, UAT-10 | SDS 6.3, 7.5, 8.4, 9 | AZ-010: `PriceCoverageTests.SharedVectorsMatchCoverageAndStructuredDiagnostics`, `price-coverage.test.mjs`, `PriceRuleSqlTests.EditorEnforcesRolesCsrfAndUatGapWhilePublicPageShowsOnlyCommittedPrices`, `ReplacementUsesSerializableLockAndRejectsConcurrentStaleAndAbaVersions`, `PriceLockTimeoutRetriesWithFreshTransactionAndPreservesCommittedSetWhileWaiting`, `FailuresAfterDeactivateOrInsertRollbackAndReadersWaitForCommittedSet`, `ReplacementAndSeedPreserveHistoricalBookingAndPriceRowsWithNarrowRuntimeGrants`. |
| Giờ chơi, thời lượng, lead và walk-in | BR-01, BR-02, BR-05, R1, phần quy tắc thuần FR-BKG-02 | SDS 6.2, 15.2 | AZ-011: `BookingTimeRulesTests.OperatingDayAlignmentAndDuration`, `RejectsMisalignedSecondsAndNonlocalInputs`, `OrdinaryAndOnlineCompareExactSecond`, `WalkInDerivesStartAndChecksEnd`, `MissingSettingsAndUnrepresentableLocalNowFailClosed`. Phần ghép dịch vụ và kiểm dữ liệu hiện hành thuộc AZ-012. |
| Overlap và khoảng trống | BR-03, BR-04, R1, phần quy tắc thuần FR-BKG-02 | SDS 6.2, 9, 15.2 | AZ-011: `BookingOccupancyRulesTests.OverlapPrecedesGapForEveryBlockingStatus`, `NearestNeighborsIgnoreOtherDatesCourtsCancelledAndOldGaps`, `RescheduleExcludesOnlyTheAuthorizedBookingFromBothRules`, `EmptyCourtUsesOperatingDayBounds`, `MalformedOccupancyFailsClosedInAnyOrder`, `WalkInNormalizationStillRequiresOverlapAndGapChecks`. `SrsGapExamples` xác nhận phần Gap Rule của UAT-03, gồm mã `BKG_GAP_30` cho 09:30–10:30. Kiểm transaction và đồng thời thuộc AZ-012/013, UI và UAT đầy đủ thuộc các mốc tiếp theo. |
| Tính giá booking | BR-07…11, R2, phần tính toán FR-BKG-03 | SDS 6.3, 9, 15.2 | AZ-011: `PricingCalculatorTests.SrsPriceExamplePreservesFourExactContiguousBlocks` xác nhận riêng phép tính UAT-01: 220.000 → 198.000 → 60.000 ₫. Các test `DayTypeFollowsLocalStartThroughMidnight`, `LocalSaturdayCanStartWhileNowIsFridayUtc`, `CrossingBothPriceBoundariesUsesAllThreeBands`, `R2FractionalBlockAndRoundOrder`, `WholeVndDiscountDepositCapAndWalkIn`, `PercentPrecisionAndMaximumPriceDuration` kiểm block, loại ngày, làm tròn, cọc và các biên. BR-10: `FailsClosedForEmptyIncompleteOverlappingOrMalformedPriceSets` và bộ vector AZ-010 ở trên. `InvalidInputsAndWalkInModeMismatchCannotProduceAQuote` và `MixedCoverageErrorsUseEarliestInvalidSlotAndInputCannotMutateQuote` kiểm đầu vào sai, thứ tự lỗi phủ giá và tính bất biến. Preview endpoint, bản ghi, UI và realtime vẫn cần kiểm ở các mốc triển khai tương ứng. |
| Lịch sân đọc SQL và UI vận hành | FR-SCH-01/02/03/06/07/10/11, FR-BC-05, UC-11, BR-01/03/05, NFR-PERF-02/06, NFR-USA-01, NFR-LOC-01/02, phần lịch của UAT-07 | SDS 7.4, 7.8, 8.4 | AZ-014: `ScheduleSqlTests.ProjectsCommittedDayAndContactFinancialSnapshots`, `FailsClosedOnOverlappingAndMalformedStoredIntervals`, `ScheduleReadWaitsForCommittedBookingAndDoesNotChangeState`, `ConcurrentScheduleReadersReleaseLocksForRealBookingCreate`, `MeasuresAuthenticatedScheduleCommandsAndLatencyWithRepresentativeRows`. `schedule-grid.test.mjs` kiểm 36 slot, gộp ô, contrast, giờ Việt Nam, thanh toán, bàn phím và phản hồi cũ. Chrome HTTPS kiểm UI tiếng Việt, bàn phím, sticky, XSS và mất phiên ở 1280/820/390 px trên SQL fixture. Đo p95 qua MVC TestServer có xác thực, một ngày/chi nhánh. |
| Phạm vi lịch và panel | FR-SCH-02/04/05, FR-SYS-01, NFR-SEC-01/02/05/06/08/11/12 | SDS 7.4, 7.8, 8.4, 8.5 | `ScheduleSqlTests.EnforcesScheduleRolesBranchIdorAndNoStoreWithBoundaryAudit` kiểm phiên thiếu, cũ hoặc hết hạn (401), đơn ngoài chi nhánh Operations (403), đơn không tồn tại (404), actor ngừng hoạt động, thay đổi vai trò và chi nhánh, audit từ chối và no-store. FR-SCH-04/05 mới có lựa chọn giờ và panel chỉ đọc. Form ghi và thao tác vòng đời thuộc các mốc sau. FR-SCH-08 thuộc AZ-020. FR-SCH-09 chưa triển khai. |
| Biên quyền, cấu hình và thời gian đặt sân | FR-BKG-01…04, BR-03/05/28, R1/R3 | SDS 6.2–6.3, 9.2 | AZ-012: `CurrentUserTests.CookieSignOutRevokesOnlyTheDepartingBookingLookupSession` pass Offline, gồm lượt tra cứu chưa cấp xong. Các ca SQL `BookingSqlTests.ExactLookupProofExpiresAndIsBoundToSessionActorAndCurrentAuthorization`, `MalformedStoredOccupancyFailsClosedWithoutCandidate`, `PreviewWaitsForCoherentConfigurationWithoutWriting` và `SequenceWaitAcceptsExactLeadAndUsesSameFinalSecondForDeadline` pass trên SQL Server cô lập. |
| Dịch vụ lịch trống và preview | FR-BKG-01…03, FR-POR-01/11, FR-SYS-01, BR-01…05/07…11/28 | SDS 6.2–6.3, 9.2 | AZ-012: `BookingSqlTests.AvailabilityAndPreviewUseDayNeighborsWithoutWritingOrExposingOwners` kiểm 36 slot, lịch kề (phần service UAT-03), trạng thái chặn, dữ liệu tối thiểu và preview chỉ đọc. `InvalidPricesFailClosedAndRuntimeGrantsDenyUnrelatedWrites` kiểm không dùng giá fallback. |
| Tạo đơn Single và snapshot | FR-BKG-01…05/10, FR-POR-03/11, BR-28/29, DC-05/06/09/10/14, UC-12/23/24, R1/R2/R3/R5/R7 | SDS 6.2–6.3, 9.2–9.5 | AZ-012: `BookingSqlTests.CounterCreatePersistsExactQuotesAndKeepsHistoricalSnapshots` (giá và snapshot trong UAT-01, nửa đồng, cọc 0 trong UAT-25), `OnlineOwnIdentityLeadContactAndCounterPaymentDeadlinesUseCurrentState` (ownership, khác chi nhánh và snapshot trong phần service UAT-23/36/37/38), `CounterScopeRequiresActorBoundExactLookupAndRevalidatesPhoneAndLifecycle`, `SequenceUsesOperatingDayAcrossCourtsAndStopsAtMaximum`, `SqlFailureRollsBackSequenceBookingBlocksAndSuccessAudit`. |
| Khóa nền tảng đặt sân | FR-BKG-04, BR-06, DC-06 | SDS 9.2–9.5 | AZ-012: `BookingSqlTests.CreateWaitsForRealLifecycleChangeAndRechecksActiveResources`, `CreateWaitsForConfigurationAndUsesCommittedSnapshot`, `WaitForSequenceUsesFreshOnlineLeadAndRollsBackWithoutAllocation`, `ContendingSameCourtCreatesCommitExactlyOneBooking`, `SameDateAcrossCourtsContendsOnSequenceWithoutDuplicateCodes` kiểm khóa thật trong SQL. |
| Retry, receipt và phục hồi commit | FR-BKG-04/05, BR-06, R3/R5, DC-06 | SDS 7.8, 9.2–9.5 | AZ-013: `BookingRequestTests`, `BookingRetryPolicyTests` và các ca SQL `BookingSqlTests.TransientRollbackRetriesFreshContextAndExhaustionAuditsOnce`, `RetryRevalidatesTimeAndCancellationLeavesNoCommittedWrites`, `LostCommitAcknowledgementRecoversReceiptAndRetriesOnlyRead`, `UnresolvedCommitReturnsControlledErrorAndSameKeyCanBeRetried`, `RecoveryTimeoutPreservesCommittedBookingWithoutFailureAudit`, `CancellationAfterSqlCommitKeepsDurableSameKeyReplay`, `ReceiptIndexCollisionRollsBackThenReplaysWithFreshContext`, `ConcurrentSameKeyEquivalentPayloadCreatesOnceAndReplays`, `ConcurrentDifferentPayloadConflictsAndSameKeyAcrossActorsIsIndependent`, `ReplayIgnoresCreateOnlyChecksButRequiresCurrentAuthorizationAndUsesPersistedState`, `CounterReplayDoesNotRequireExpiredLookupButCannotCrossCurrentBranch`. |
| Cạnh tranh cùng slot | FR-BKG-04, BR-06, NFR-REL-03 | SDS 9.2–9.6 | AZ-013: `BookingSqlTests.FiftyIndependentSameSlotRequestsCommitOnlyOneBooking` và `ThousandIndependentSameSlotRequestsCommitOnlyOneBooking` đưa 50/1.000 lời gọi đồng thời vào service dùng SQL Server thật. TRX ghi riêng số lời gọi trong service và số giao dịch SQL đang giữ kết nối. Truy vấn SQL độc lập kiểm số cặp booking chồng lấn. Đây là bằng chứng cấp service của UAT-02. Kiểm làm mới lưới và realtime cần UI. |
| Giới hạn Online Pending | FR-POR-10, FR-SYS-01, BR-06 | SDS 6.3, 9.2 | AZ-013: `BookingSqlTests.ConcurrentOnlineRequestsAcrossCourtsAndBranchesRespectGlobalCustomerCapacity`, `PendingLimitCountsExpiredAndExcludesOtherChannelsAndStatusesAtBoundaries` và `PendingCapacityWaitsForSettingsWriterAndUsesLoweredLimit` kiểm phần quota của UAT-29. Phần lịch cố định cần bằng chứng riêng. |
| Đặt sân, lịch cố định | FR-BKG, FR-FIX | SDS 6.2, 6.5, 9 | `BookingServiceTests`, `ConcurrencyTests` |
| Form đặt sân tại quầy, tạo đơn và chọn khách | UC-12, FR-SCH-04/05, FR-BKG-01…05/07/10, FR-CUS-01/03, BR-01…11/20/28/29, DC-05/06/09/10/14, NFR-PERF-03/04, NFR-SEC-04/07 | SDS 6.2/6.3, 7.4/7.8, 8/9 | AZ-015: `ScheduleSqlTests.CounterFormEnforcesScopeCsrfAndIndependentRateLimits`, `CounterPreviewAndCreatePersistUatSnapshotsAndReplay`, `CounterCustomerLookupAndQuickAddReuseScopeAndNormalizeDuplicates`, `CounterHttpOperatorsContendAndGapReturnsFieldWithoutWrites`. `booking-form.test.mjs` kiểm debounce, phản hồi lỗi thời, khóa và phân loại lỗi khi gửi lại. UAT-01/02/03/07/25 chỉ tính phần Counter, lịch máy hiện tại, Gap Rule, phạm vi chi nhánh và cọc 0. Realtime, báo cáo, lifecycle và WalkIn thuộc các mốc sau. |
| Tải tạo đơn và khôi phục khi mất phản hồi | FR-BKG-03/04/05, BR-06, NFR-PERF-03/04, NFR-SEC-04/07, NFR-REL-03 | SDS 7.8, 9.2–9.6 | `ScheduleSqlTests.CounterFixedRateHttpCreatesPreserveSqlIntegrity` kiểm 50 request/giây qua MVC TestServer với SQL thật và rate limit theo actor. `AuthenticationBoundaryTests.CounterAuthenticationFailureReturnsSafeNoStoreProblem` kiểm lỗi xác thực trước controller. Chrome `ProjectsCommittedDayAndContactFinancialSnapshots` kiểm phản hồi mất hoặc thiếu, cảnh báo điều hướng, hồi đáp tạo khách đến muộn và replay một receipt đã commit. |
| Thu cọc và check-in | UC-16/17, FR-SCH-05, FR-LIF-01/02/03, FR-PAY-01/02/03/04 trong phạm vi cọc, BR-06/12, DC-05/06/07/09/10/14, NFR-REL-04 | SDS 6.4, DATABASE_DESIGN §2.9/2.10/2.12 và §5 | AZ-016: `BookingLifecycleRulesTests.StateChangingEdgesMatchSrsMatrix`, `BookingSqlTests.CashDepositsAndCheckInPersistAndReplayAcrossRowVersions`, `VerifiedManualTransferIsUniqueAcrossBookingsAndActorScopes`, `LifecycleCashLedgerAndReceiptRollBackTogether`, `LifecycleDepositRecoversRealCommitAndCallerCancellation`, `ScheduleSqlTests.LifecycleHttpValidatesAuthorityAndRecoversThePersistedPayment`. UAT-14 áp dụng ghi cọc trùng và UAT-07 áp dụng phạm vi chi nhánh cho panel và mutation. |
| Quyết toán và hoàn tất | UC-18, FR-LIF-04, FR-PAY-01/02/03/04 trong phạm vi thu thực nhận và sổ quyết toán, BR-13, DC-08/09, NFR-SEC-07, NFR-REL-04 | SDS 6.4, 7.8, 9.4 và DATABASE_DESIGN §5 | AZ-017: `BookingSettlementRulesTests.CompletionUsesNetAndCapsNewPaymentByGross`, `BookingSqlTests.FinalSettlementReplaysPartialAndZeroPaymentCompletion`, `FinalSettlementSeparatesOpenRefundsAndAnonymousPoints`, `FinalSettlementSharesManualTransferIdentityWithDepositsAndOtherFinals`, `FinalSettlementRollsBackPaymentBookingPointsAndReceipt`, `FinalSettlementZeroPaymentRollsBackAndRecoversCallerCancellation` và `ScheduleSqlTests.FinalSettlementHttpScopesMutationAndZeroReceipt`. UAT-07 phần phạm vi Operations, UAT-14 phần cùng yêu cầu ghi thu và UAT-25 phần hoàn tất không sinh Payment 0. |
| Ghi điểm và điều chỉnh quyết toán Completed | FR-LOY-01/02/03, FR-TIER-02, BR-15/16/17, R2, DC-08/09, NFR-REL-04 | SDS 6.4, 6.7, 9.4 | AZ-017: `BookingSettlementRulesTests.TargetFloorsDiscountedConfirmedMoney`, `DeltaUsesEntireLedgerAndPreservesNonbookingBalance`, `TierSelectionUsesThresholdsAndNeverDowngrades`, `BookingSqlTests.FinalSettlementsContendOnCustomerAcrossActorsAndCourts`, `FinalSettlementCompletedAdjustmentPreservesHistoryAndReusesSignedLoyalty`. UAT-06 phần sổ điểm và nâng hạng, UAT-22 phần điều chỉnh terminal và điểm, UAT-27 phần delta trên fixture đã hoàn và khoản điều chỉnh tăng có chứng từ. |
| Final review quyết toán và preview | FR-LIF-04, FR-LOY-02/03, NFR-REL-04, NFR-PERF-04 | SDS 6.4, 6.7, 7.8, 9.4 | `BookingSqlTests.FinalSettlementWaitsForTierWriterAndReadsCommittedThreshold` kiểm khóa với writer AZ-009. `FinalSettlementCompletedAdjustmentPreservesHistoryAndReusesSignedLoyalty` kiểm thu dương có delta 0 và cùng khóa giữa hai operation. Chrome kiểm phản hồi đến muộn sau khi mở lại panel. Full 419 ca gồm 111 SQL Server. Preview Full p95 143,40 ms. Ba cặp benchmark giữ 155 booking, 5 warmup, 35 request tuần tự và 8 lệnh SQL. Cả hai phiên bản vượt 150 ms ở ba cặp trên máy local. README ghi p50, p95, max và điều kiện đo. |
| Hủy đơn, hoàn tiền và phiếu nội bộ | UC-19/20, FR-LIF-05, FR-POR-05, FR-INV-01/02/04, FR-BNK-15, BR-14/17, R1–R3 | SDS 6.4, 7.8, 9.4, 12 | AZ-018: `CancellationReservesOnlyOnceAndSettlementWritesThePositiveLedger` và `CancellationRechecksCutoffAndRollsBackStateRefundAndReceipt` kiểm các phần sổ tiền, cutoff, rollback của UAT-05/14. `StaffCanReserveOnlyObjectiveOverpaymentUnderConcurrentDifferentKeys`, `RejectingErroneousMandatoryRefundReplacesItAtomically` và `OutsideRefundRespectsBankSourceAndReferenceWithoutBookingLedgerWrites` kiểm quyền, hạn mức, nghĩa vụ thay thế và tách sổ. `CompletedRefundReusesSignedLoyaltyWithoutReopeningOrDowngrading` kiểm phần điều chỉnh âm UAT-06/22/27. `InvoicePreviewIsReadOnlyAndConcurrentPrintsHaveDistinctCopyNumbers` kiểm preview và phát hành phiếu. Máy in vật lý còn chờ. |
| Chuyển trạng thái và luồng tích hợp còn lại | FR-LIF-06/07, FR-BNK, FR-RPT, FR-POR-07 | SDS 6.4, 9.4, 12 | Worker, cổng lịch sử điểm, đối soát tự động và báo cáo được kiểm ở các milestone tương ứng. |
| Khóa nguồn, phục hồi ghi sổ và giao diện AZ-018 | FR-LIF-05, FR-POR-05, FR-INV-04, FR-LOY-03, NFR-REL-04 | SDS 6.4, 7.8, 9.4, 12 | `CancellationHttpScopesOwnershipAndEnforcesCsrfAndRowVersion` kiểm chủ đơn, chi nhánh và lỗi HTTP. `CancellationCompetesWithDepositOrCheckInUnderTheSameCustomerLock`, `RefundApprovalAndSettlementSerializeAcrossManagersAtTheSourceLock`, `RefundAndCompletionWaitOnOneCustomerAndPreserveBothPointDeltas` kiểm khóa SQL thật. `PayoutRollsBackAllStagesAndRecoversCancellationAfterCommit` kiểm rollback từng giai đoạn và receipt sau commit. Chrome tin cậy ở 1280/820/390 px kiểm hủy sớm/muộn, Staff chỉ xem phần duyệt/thực trả, Manager duyệt rồi thực trả, tìm lại biên nhận sau mất phản hồi, phiếu A5 và bản in lại 80 mm. |
| Cổng khách hàng | FR-POR-01…13, FR-BKG-10, FR-CUS-03, UC-24/40, BR-28/29, DC-03/14/15, UAT-36…38 | SDS 6.2, 7.6, 9 | `BookingContactTests`, `CustomerAccessSecurityTests`, `SqlServerModelTests`, E2E |
| Tìm sân và lưu nháp | FR-POR-01, UC-23 và bước chọn sân của UC-24, BR-01…05/07…11/28, R7 | SDS 7.6/7.8 | `ScheduleSqlTests.CustomerDraftIsPrivateAndDoesNotReserveOrWriteBooking` kiểm hai khách cùng giờ, hai phiên cùng khách, thu hồi giờ trống sau khi nhân viên đặt và ledger. `CustomerDraftExpiresAndRequiresFreshPriceAndActiveSession` kiểm TTL, thay đổi giá và SecurityStamp. `CustomerGridAndQuoteMeasureCommittedReads` đo hai endpoint. `portal-search.test.mjs` kiểm chọn dải liên tục. Xác nhận thông tin và tạo đơn thuộc AZ-022. |
| Xác nhận tại quầy và cập nhật số qua SMS | FR-POR-03/10/11/12, FR-BKG-04/05/10, FR-AUTH-14/15/17, FR-CUS-03, UC-24/40, BR-28/29, R6/R7 | SDS 6.2, 7.6/7.8, DB §5 | `ScheduleSqlTests.OnlineConfirmationSnapshotAndUnchangedVerifiedPhoneKeepProfileAndLedger`, `OnlineConfirmationPhoneProofRollsBackAndRecoversLostCommit`, `OnlineConfirmationRechecksPhoneOwnershipExpiryAndConflictingBooking` và `GoogleOidcTests.GoogleOnlyBookingContactRequiresFreshProofForDraftAndTarget`. Chrome test qua Kestrel với SMS fixture. Tích hợp VietQR và kết quả thanh toán thuộc AZ-023. |
| Hồ sơ khách hàng | FR-CUS-01…03, FR-POR-08, UC-22, R3/R6 | SDS 6.7, 7.6, 8.1–8.4 | AZ-009: `CustomerConfigurationSqlTests.OperationsScopeIsAppliedBeforePagingAndExactLookupDoesNotGrantDetail`, `CounterAndDeactivationProtectLinksWalkInAndOpenFinancialSources`, `AccountLifecycleSqlTests.ProfileBindsOtpToOwnerAndVersionAndInvalidatesBothSessions`, `GoogleOidcTests.GoogleOnlyProfileRequiresFreshProofFromItsLinkedSubject`. |
| Lịch sử điểm ở cổng khách | FR-POR-07 | SDS 6.7 | Dự kiến AZ-027. Phần ghi sổ booking được truy vết tại dòng AZ-017. Booking kèm xác minh điện thoại thuộc AZ-022. |
| Báo cáo | FR-RPT-01…09 | SDS 11 | `ReportServiceTests` (đối soát SQL) |
| Hệ thống | FR-SYS-01…06 | SDS 10, 13, 14 | Worker tests, chạy `--verify` trong CI |
| Chọn thanh toán, PayRef, VietQR và kết quả | FR-BNK-01/02/03/14, FR-POR-03/13, UC-24/32 (trình bày) | SDS 18.1–18.5/18.8, DB §5 | `ScheduleSqlTests.OnlineBankResultReadsLedgerAndEnforcesOwnershipAndDeadlines`, `OnlineBankSelectionRechecksConfigurationAndRecoversCollisionsAndLostCommit`, `OnlineBankPhoneProofRollsBackAndRecoversWithFreshSession`, `OnlineBankCapsHoldAtStartAndZeroDepositRequiresNoTransfer`, `VietQrTests.MatchesIndependentPayloadVectors`, `VietQrTests.RejectsAmbiguousFieldsAndAmounts`. QR giả lập giải mã qua ZXing.Net. |
| Đối soát và ghi nhận chuyển khoản | FR-BNK-04…18, BR-24 | SDS 18 | `BankReconciliationTests`, `BankWebhookSecurityTests`, UAT-15…21 thuộc AZ-024/025 và real gate. |
| Phân quyền | NFR-SEC-01, mục 10 | SDS 8.4 | `AuthorizationMatrixTests` |
| Kiến trúc, chất lượng mã | NFR-MNT-03, NFR-PERF-06 | SDS 3.3, 15 | `ArchitectureTests`, `QueryCountTests` |

## 12. Tiêu chí nghiệm thu

### 12.1. Kịch bản UAT bắt buộc
| # | Kịch bản | Kết quả mong đợi |
|---|---|---|
| UAT-01 | `staff1_1` đặt sân Cầu Giấy 16:30–18:30 thứ Tư cho `customer1` | Giá và cọc khớp ví dụ 6.3 (theo bảng giá seed); ô sân hiện ngay trên máy lễ tân thứ hai |
| UAT-02 | Hai lễ tân cùng đặt ô 10:00–11:00 sân 1 trong cùng giây | Đúng một thành công; người còn lại thấy thông báo xung đột, lưới được làm mới |
| UAT-03 | Đặt 09:30–10:30 khi sân có đơn 08:00–09:00 và 11:00–12:00 | Bị từ chối `BKG_GAP_30` |
| UAT-04 | customer3 đặt online tại quầy, không cọc | Tại H=min(now+2h,Start) hủy trong <=120s, giải phóng sân. |
| UAT-05 | Hủy đơn đã cọc trước 24 giờ / sau 24 giờ | Lần đầu tạo yêu cầu hoàn 100%; Refund chỉ sau thực trả; lần sau giữ tối đa cọc |
| UAT-06 | Hoàn tất đơn khiến khách vượt 500 điểm | Điểm cộng đúng, hạng lên Bạc ngay, hiển thị ở cổng khách |
| UAT-07 | manager1 mở schedule và reports branchId=2 | Cả hai 403, không lộ dữ liệu. |
| UAT-08 | `customer1` mở `/portal/bookings/{id}` của `customer2` | 404 |
| UAT-09 | Đăng ký lịch cố định có 1 tuần trùng | Tạo 3 đơn, báo rõ tuần bị bỏ và lý do |
| UAT-10 | Admin sửa bảng giá để hở 17:00–18:00 | Huy hiệu đỏ, không lưu được; bảng giá cũ còn nguyên |
| UAT-11 | Đăng nhập sai 5 lần | Bị khóa 15 phút; ghi audit |
| UAT-12 | In hóa đơn đơn đã hoàn tất | Đúng khổ A5 và 80 mm, nhãn "Đã thanh toán" |
| UAT-13 | Admin xem báo cáo tháng, so sánh với script SQL độc lập | Sai lệch 0 |
| UAT-14 | Bấm đúp nút "Thu tiền" | Chỉ một `Payment` được tạo |
| UAT-15 | Khách đặt online, chuyển đúng số tiền và nội dung | Đơn `Confirmed` ≤ 10 giây, trang khách tự cập nhật, lưới lễ tân đổi màu |
| UAT-16 | Chuyển thiếu rồi chuyển bù | Lần 1 `Pending` + "còn thiếu"; lần 2 `Confirmed` |
| UAT-17 | Chuyển thừa | `Payment` không vượt `FinalAmount`; phần thừa vào hàng đợi hoàn tiền |
| UAT-18 | Chuyển sai nội dung | `Unmatched`; Manager chỉ gán vào Pending đúng branch, định danh tài khoản và hạn; đủ cọc thì `Confirmed` |
| UAT-19 | Chuyển sau khi đơn bị tự hủy | Không hồi sinh đơn; vào hàng đợi "Cần hoàn tiền" |
| UAT-20 | Nhà cung cấp gửi lại cùng giao dịch 20 lần; gọi webhook không/sai khóa | Đúng một `Payment`; yêu cầu sai khóa nhận 401 |
| UAT-21 | Tắt webhook, đối soát định kỳ | Fake test khi bật tính năng; real conditional API support, <=5 phút khi hỗ trợ; không báo đạt real nếu chưa chạy. |
| UAT-22 | Hủy Completed/NoShow; chỉnh ledger Completed | Hủy bị từ chối, NoShow không điểm, delta điểm đúng. |

### 12.2. Định nghĩa hoàn thành (DoD)
v1.0 đạt khi: (1) toàn bộ yêu cầu mức M được triển khai và có test; (2) toàn bộ UAT của baseline được đánh giá theo gate demo/real R5; UAT-21 conditional; (3) toàn bộ test nghiệp vụ hiện có và test mới xanh trong CI; (4) kiểm thử đồng thời NFR-REL-03 đạt trên SQL Server thật; (5) không còn lỗ hổng mức Cao/Nghiêm trọng theo quét tự động và rà soát OWASP Top 10; (6) đối với real release, đã chạy thử giao dịch thật số tiền nhỏ và runtime được hỗ trợ; (7) có tài liệu vận hành và chạy được `--seed-only`, `--verify` trên máy sạch.

## 13. Điểm cần chốt và rủi ro

### 13.1. Decision register
D-01…D-22 và các quy tắc chi tiết R1–R7 nằm tại [DECISIONS.md](DECISIONS.md), là phần bổ sung bắt buộc của SRS v2.3. Không có bảng quyết định song song.

### 13.2. Rủi ro
| Mã | Rủi ro | Khả năng | Tác động | Biện pháp |
|---|---|---|---|---|
| R-01 | Đặt trùng khi tải cao | TB | Rất cao | Chỉ mục khóa phạm vi, retry, test đồng thời trên SQL Server thật |
| R-02 | Lưới lịch 36×N chậm/khó dùng trên tablet | TB | Cao | CSS Grid thuần, JSON gọn, thử sớm ở Sprint 3 |
| R-03 | Thiếu kinh nghiệm bảo mật web | Cao | Cao | Danh sách kiểm OWASP từng sprint, test phân quyền tự động |
| R-04 | Phạm vi phình do tính năng S/C | Cao | TB | Khóa phạm vi mức M trước; S/C làm khi còn thời gian |
| R-05 | Lệch múi giờ giữa máy chủ Linux và Windows | Thấp | Cao | Dịch vụ đồng hồ duy nhất; test với múi giờ máy chủ khác nhau |
| R-06 | Khóa mã hóa phiên mất khi triển khai lại → mọi người bị đăng xuất | TB | Thấp | Lưu khóa trong DB |
| R-07 | Test trên EF InMemory không phát hiện lỗi giao dịch/đồng thời | Cao | Cao | Thêm test trên SQL Server thật (Testcontainers) |
| R-08 | Nhà cung cấp gián đoạn, webhook bị lỡ | TB | Cao | Đối soát định kỳ + gán thủ công + nhân viên vẫn ghi nhận tay |
| R-09 | Lộ khóa webhook, kẻ xấu giả mạo thông báo đã nhận tiền | Thấp | Rất cao | Khóa dài ngẫu nhiên, xoay khóa, giới hạn IP nếu có, cảnh báo bất thường, đối chiếu sao kê hằng ngày |
| R-10 | Khách nhập sai nội dung chuyển khoản | Cao | TB | Hàng đợi `Unmatched`, QR điền sẵn nội dung, hướng dẫn rõ |
| R-11 | Máy chủ phải truy cập được từ Internet để nhận webhook | TB | TB | Tên miền + HTTPS ở Staging/Production; đường hầm HTTPS khi phát triển |
| R-12 | Mã VietQR sinh tại server bị một số ngân hàng từ chối | Thấp | Cao | Quét thử nhiều app ngân hàng; phương án dự phòng dùng QR của nhà cung cấp |

## Phụ lục A. Danh mục mã lỗi nghiệp vụ
| Mã lỗi | Thông báo hiển thị (vi-VN) | Quy tắc |
|---|---|---|
| `BKG_OUTSIDE_HOURS` | Chỉ nhận đặt sân trong khung 06:00 – 24:00. | BR-01 |
| `BKG_INVALID_MINUTE` | Giờ bắt đầu và kết thúc phải ở phút :00 hoặc :30. | BR-01 |
| `BKG_DURATION_MIN` | Thời lượng tối thiểu là {min} phút. | BR-02 |
| `BKG_DURATION_MAX` | Thời lượng tối đa là {max} phút. | BR-02 |
| `BKG_OVERLAP` | Sân đã có người đặt trong khung giờ này. | BR-03 |
| `BKG_GAP_30` | Lịch đặt này để lại khoảng trống 30 phút không thể sử dụng. Vui lòng chọn giờ sát lịch kề bên hoặc chừa từ 60 phút. | BR-04 |
| `BKG_PAST` | Không thể đặt sân vào thời điểm đã qua. | BR-05 |
| `BKG_CONCURRENCY` | Khung giờ vừa được người khác đặt. Vui lòng chọn khung giờ khác. | BR-06 |
| `BKG_INVALID_STATE` | Thao tác không hợp lệ với trạng thái hiện tại của đơn. | BR-12..14 |
| `BKG_FORBIDDEN` | Bạn không có quyền thực hiện thao tác này. | RBAC |
| `PRC_NOT_COVERED` | Bảng giá chưa phủ kín khung giờ này, vui lòng liên hệ quản trị. | BR-07, 10 |
| `PRC_OVERLAP` | Các khung giá bị chồng lấn. | BR-10 |
| `PAY_EXCEEDS` | Số tiền vượt quá số còn phải thu. | BR-12 |
| `PAY_INVALID_STATE` | Đơn ở trạng thái hiện tại không thể ghi nhận khoản thanh toán này. | BR-12, 13 |
| `FIX_ALL_CONFLICT` | Cả 4 tuần đều xung đột, không tạo được lịch cố định. | BR-18 |
| `FIX_DUPLICATE` | Đã có chuỗi active còn hiệu lực trùng sân, thứ, cả hai mốc giờ và có khoảng ngày giao nhau. | UC-14, FR-FIX-04 |
| `FIX_INACTIVE` | Yêu cầu hủy mới nhắm vào lịch đã inactive. | UC-15, BR-19 |
| `BKG_WALKIN_CHANGED` | Khung nhận sân theo giờ server đã đổi. Xem lại và xác nhận khung mới. | UC-13, BR-05 |
| `CUS_PHONE_DUP` | Số điện thoại đã tồn tại trong hệ thống. | BR-20 |
| `AUTH_INVALID` | Định danh hoặc mật khẩu không đúng. | FR-AUTH-01 |
| `AUTH_OTP_INVALID` | Mã xác thực không dùng được cho thao tác này. | BR-26 |
| `AUTH_OTP_LIMIT` | Vượt giới hạn xác thực, vui lòng thử lại sau. | BR-26 |
| `CUS_CONTACT_DUP` | Không thể sử dụng thông tin liên hệ này. | BR-20/27 |
| `BKG_CONTACT_REQUIRED` | Nhập tên và số điện thoại liên hệ hợp lệ. | BR-29 |
| `AUTH_LOCKED` | Tài khoản tạm khóa do đăng nhập sai nhiều lần. Thử lại sau {minutes} phút. | FR-AUTH-03 |
| `RATE_LIMITED` | Bạn thao tác quá nhanh, vui lòng thử lại sau ít phút. | NFR-SEC-07 |
| `BNK_UNMATCHED` | (Nội bộ) Giao dịch chưa khớp đơn nào, chờ đối soát. | BR-24 |
| `VAL_REQUIRED`, `VAL_FORMAT` | Trường {field} là bắt buộc / không đúng định dạng. | Chung |
| `IDEMPOTENCY_CONFLICT` | Khóa thao tác đã dùng cho nội dung khác; tạo yêu cầu mới sau khi kiểm tra. | FR-PAY-02 / DB §5 |

## Phụ lục B. Quy tắc chi tiết v2.3
Áp dụng [DECISIONS.md](DECISIONS.md) R1–R7, D-17a/D-17b và D-20–D-22. AZ-R01…AZ-R12 của v2.1 được thay bằng các nhóm R1 (thời gian/trạng thái), R2 (tiền/điểm), R3 (quyền), R4 (ngân hàng), R5 (vận hành), R6 (xác thực/liên hệ), R7 (đặt sân nhiều bước); mã FR/BR/UC/UAT giữ nguyên. Các quy tắc chi tiết là một phần của SRS; các ví dụ không được dùng thay công thức.

### UAT bổ sung
| ID | Kịch bản | Kỳ vọng |
|---|---|---|
| UAT-23 | Customer đặt sân khác chi nhánh; giả customerId | Thành công cho chính mình, không truy cập khách khác |
| UAT-24 | Hủy đơn đã trả đủ trước/sau 24h | Yêu cầu hoàn đúng, doanh thu chưa giảm cho đến thực trả |
| UAT-25 | Cọc 0 hoặc đã trả đủ | Xác nhận/hoàn tất không sinh Payment 0 |
| UAT-26 | Cọc thiếu quá hạn và webhook cạnh tranh worker | Không hồi sinh, không sai tiền, tạo hàng đợi hoàn |
| UAT-27 | Hai hoàn nhỏ vượt ngưỡng 10.000, sau đó chỉnh tăng có chứng từ | Điểm ròng đúng delta, không trùng Award. |
| UAT-28 | Đổi lịch tăng/giảm giá; đổi bảng giá | Trạng thái/hạn cọc đúng, snapshot lịch sử không đổi ngoài lần đổi lịch được audit |
| UAT-29 | Đặt song song nhiều sân cùng khách; gửi lại tạo lịch cố định | Không vượt giới hạn, không sinh lịch trùng |
| UAT-30 | Webhook lặp, hoàn tiền thừa chưa hạch toán | Một khoản thu; không trừ doanh thu sai |
| UAT-31 | Login local qua username/email/SĐT verified; thử liên hệ chưa verified, định danh mơ hồ và dùng email/phone cho nhân sự | Chỉ đúng User đăng nhập; vai trò và Remember Me đúng; thất bại không lộ tài khoản |
| UAT-32 | Đăng ký email-only ngoài gmail, phone-only và Google-only bằng fake OIDC; thử trùng hồ sơ quầy | User/Customer Đồng/0 điểm cùng commit, Google-only không cần hash; không tự gắn hồ sơ |
| UAT-33 | OTP sai scope, sai 5 lần, biên 15 phút, resend trước 30 giây, vượt 5 suất/giờ và consume đồng thời | Từ chối đúng biên, mã cũ mất hiệu lực sau resend thành công, đúng một consume |
| UAT-34 | Liên kết Google có/thiếu proof hai phía, thử gỡ phương thức cuối và callback bất hợp lệ | Chặn thiếu proof, replay, token sai và gỡ phương thức cuối |
| UAT-35 | Xác thực/đổi liên hệ và reset qua từng kênh, thử OTP của mục đích khác | Không ghi đè trước verify; stamp đổi khi commit; phiên cũ mất hiệu lực |
| UAT-36 | Chọn slot mobile, Tiếp theo, sửa giá/CustomerId từ client và tạo xung đột phút cuối | Chưa tạo đơn ở preview, server tính lại/chặn xung đột, draft giữ dữ liệu hợp lệ |
| UAT-37 | Phone autofill/trống, checkbox tắt/bật, giữ số verified, OTP hết hạn, số trùng hoặc Booking rollback | Snapshot-only không OTP; OTP chỉ khi cần; profile và Booking cùng commit hoặc cùng rollback |
| UAT-38 | Hoàn tất luồng quầy/VietQR rồi đổi liên hệ profile; đối chiếu walk-in khách lẻ | Hiển thị kết quả đúng, snapshot cũ giữ nguyên, walk-in không buộc phone |
