# SRS — Đặc tả yêu cầu hệ thống Quản lý Sân Cầu Lông (Web ASP.NET Core)

*Software Requirements Specification · v2.1 · Môn PRN212 · Kế hoạch triển khai hệ thống web*

| Phiên bản | Nội dung | Trạng thái |
|---|---|---|
| 1.0 | Khung yêu cầu, NFR, RBAC, kịch bản UAT | Đã duyệt nội bộ |
| 2.0 | Hợp nhất thanh toán chuyển khoản tự động (VietQR + webhook), BR-17, BR-24; viết lại thành đặc tả thuần web | Chờ duyệt |

| 2.1 | Đồng bộ nghiệp vụ, dữ liệu, bảo mật và roadmap greenfield | Đề xuất |

> Baseline v2.1 đề xuất, 29/11/2026. Dự án greenfield theo giả định; chưa có mã nguồn/test cũ để xác minh. Các quyết định thay đổi nghiệp vụ trong DECISIONS.md cần chủ dự án duyệt trước khi triển khai. .NET 8 giữ vì PRN212, chỉ dùng demo/học tập; đã hết hỗ trợ 10/11/2026, production phải chuyển sang runtime được hỗ trợ.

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
                                                       ├──▶ SMTP (tùy chọn: email nhắc cọc/đặt lại mật khẩu)
                                                       └──▶ Máy in (qua hộp thoại in của trình duyệt)
```

### 2.3. Các nhóm chức năng
| Mã | Module | Mô tả ngắn | Vai trò chính |
|---|---|---|---|
| M1 | Xác thực & Tài khoản | Đăng nhập, đăng ký, đổi mật khẩu, khóa tạm | Tất cả |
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
| C-02 | Giữ nguyên toàn bộ quy tắc nghiệp vụ BR-01…BR-24 và các công thức giá/cọc/điểm; test nghiệp vụ tương ứng phải xanh trước khi xây giao diện module; tái sử dụng 213 test nếu tìm thấy và xác minh được. |
| C-03 | Mật khẩu băm BCrypt; tuyệt đối không lưu mật khẩu thô. |
| C-04 | Giao diện tiếng Việt; tiền tệ VND, định dạng `1.234.000 ₫`; ngày `dd/MM/yyyy`, giờ 24h. |
| C-05 | Chỉ bắt buộc một nhà cung cấp thông báo chuyển khoản (có môi trường thử; phí vận hành do chủ sân quyết định – D-01); không dùng SMS trả phí trong v1.0. |
| C-06 | Hệ thống không giữ tiền và không xử lý thẻ: tiền chuyển khoản đi thẳng vào tài khoản ngân hàng của chủ sân. |

### 2.7. Giả định
| Mã | Giả định |
|---|---|
| A-01 | Một múi giờ vận hành duy nhất Asia/Ho_Chi_Minh (UTC+7); giờ chơi và mốc nghiệp vụ lưu datetime2 giờ Việt Nam, chuyển đổi rõ ràng từ timestamp ngân hàng có offset; không phụ thuộc timezone máy chủ. |
| A-02 | Giờ mở/đóng cửa cố định 06:00–24:00, chưa cấu hình riêng theo chi nhánh hay ngày lễ. |
| A-03 | Thanh toán tại quầy do nhân viên xác nhận (tiền mặt/chuyển khoản); chuyển khoản của khách đặt online được tự động xác nhận (M12). Không tích hợp cổng thanh toán thẻ/ví; không tự hoàn tiền. |
| A-04 | SĐT khi đăng ký trùng hồ sơ khách vãng lai chưa liên kết tài khoản: **không tự liên kết**, hướng dẫn liên hệ quầy. |
| A-05 | Đơn sinh từ lịch cố định có trạng thái ban đầu `Pending`, thu cọc từng đơn như quy trình chung. |
| A-06 | Walk-in không yêu cầu cọc (`DepositAmount = 0`), thanh toán khi kết thúc; gắn hồ sơ khách chọn/tạo nhanh hoặc hồ sơ "Khách lẻ" (vì `Booking.CustomerId` không null). |
| A-07 | Mã đơn `BK{yyyyMMdd}-{seq}` dùng **ngày chơi** (`StartTime`); số thứ tự tăng theo ngày đó. |
| A-08 | Hạng thẻ chỉ tăng, không tự giảm. |
| A-09 | Check-in cho phép từ 30 phút trước giờ bắt đầu đến hết giờ kết thúc. |
| A-10 | Doanh thu báo cáo theo tiền thực thu (Deposit + Final − Refund theo `PaymentTime`). |
| A-11 | Đổi lịch = chuyển **cùng đơn** sang khung mới, chỉ khi còn ≥ 24 giờ trước giờ cũ, định giá lại (UC-21). |
| A-12 | Làm tròn `FinalAmount` theo `PricingCalculator` (VND, không có phần lẻ). |
| A-13 | v1.0 chạy 1 instance máy chủ web; thiết kế không cản trở scale-out về sau. |
| A-14 | Mỗi chi nhánh có thể có tài khoản nhận tiền riêng (D-02). |

### 2.8. Ngoài phạm vi (v1.0)
- Thanh toán bằng thẻ/ví điện tử qua cổng (VNPay, MoMo, ZaloPay) và tự động hoàn tiền.
- Ứng dụng di động native; push notification; SMS/Zalo OA.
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

### 3.2. Phân rã theo actor
```
Guest      : UC-03, UC-01, xem /prices và thông tin chi nhánh
Customer   : UC-01,02,04  UC-23,24,25,26  UC-32  UC-20 (đơn của mình)  UC-21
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
| FR-AUTH-01 | Đăng nhập bằng tên đăng nhập + mật khẩu. Admin/Manager/Staff vào `/ops/schedule`, Customer vào `/portal/search`. | M | Sai thông tin → thông báo chung "Tên đăng nhập hoặc mật khẩu không đúng", không lộ tài khoản có tồn tại hay không. |
| FR-AUTH-02 | Mật khẩu băm BCrypt (work factor ≥ 11); không lưu, không ghi log mật khẩu thô. | M | Cột `PasswordHash` bắt đầu bằng `$2`; log không chứa mật khẩu. |
| FR-AUTH-03 | Khóa tạm 15 phút sau 5 lần sai liên tiếp; Admin có thể mở khóa sớm. | M | Lần sai thứ 6 báo bị khóa dù nhập đúng; sau 15 phút đăng nhập lại được. |
| FR-AUTH-04 | Tài khoản `IsActive = false` không đăng nhập được; phiên đang mở bị vô hiệu trong ≤ 60 giây. | M | Khóa tài khoản đang online → thao tác kế tiếp bị chuyển về trang đăng nhập. |
| FR-AUTH-05 | Đăng xuất bằng `POST` có token chống CSRF, hủy cookie phiên. | M | Sau đăng xuất, nút Back không xem lại được trang cần quyền (`Cache-Control: no-store`). |
| FR-AUTH-06 | Đăng ký khách hàng: họ tên, SĐT (duy nhất – BR-20), email (tùy chọn), tên đăng nhập, mật khẩu ≥ 8 ký tự gồm chữ và số. Tạo đồng thời tài khoản Customer và hồ sơ khách hạng thấp nhất. | M | SĐT trùng → báo lỗi; thành công → hạng Đồng, 0 điểm, đăng nhập được. |
| FR-AUTH-07 | SĐT trùng hồ sơ vãng lai chưa liên kết tài khoản: không tự liên kết, hướng dẫn liên hệ quầy (A-04). | S | Thông báo rõ; không lộ họ tên chủ hồ sơ. |
| FR-AUTH-08 | Đổi mật khẩu (nhập mật khẩu cũ); vô hiệu mọi phiên khác của tài khoản. | M | Phiên ở thiết bị khác bị đăng xuất. |
| FR-AUTH-09 | Tài khoản do Admin/Manager cấp hoặc đặt lại buộc đổi mật khẩu ở lần đăng nhập đầu. | S | Chưa đổi thì mọi trang khác đều chuyển về trang đổi mật khẩu. |
| FR-AUTH-10 | Quên mật khẩu qua email (token dùng một lần, hiệu lực 30 phút). | C | Cần SMTP; token dùng lần 2 bị từ chối. |
| FR-AUTH-11 | "Ghi nhớ đăng nhập": chỉ Customer (14 ngày); vai trò vận hành không có tùy chọn này. | S | Cookie Admin/Manager/Staff luôn là phiên hết hạn trượt ngắn. |
| FR-AUTH-12 | Chưa đăng nhập → chuyển `/account/login?returnUrl=`; thiếu quyền → trang 403. `returnUrl` chỉ nhận đường dẫn nội bộ. | M | `returnUrl=https://evil.com` bị bỏ qua. |

### 4.2. M2 – Chi nhánh & Sân đấu
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-BC-01 | Admin thêm/sửa chi nhánh: tên (duy nhất), địa chỉ, hotline, trạng thái. | M | Trùng tên → lỗi; hotline sai định dạng → lỗi. |
| FR-BC-02 | Không xóa cứng chi nhánh đã có sân/nhân sự/đơn; chỉ tạm dừng (`IsActive = false`). | M | Không có nút "Xóa"; tạm dừng được. |
| FR-BC-03 | Không cho tạm dừng chi nhánh còn đơn tương lai chưa hủy/hoàn tất; liệt kê đơn cản trở. | S | Thử tạm dừng khi còn đơn → bị chặn kèm danh sách. |
| FR-BC-04 | Thêm/sửa sân: tên duy nhất trong chi nhánh, loại sân (Tiêu chuẩn / VIP-Thi đấu), trạng thái. Admin toàn hệ thống; Manager chỉ chi nhánh mình. | M | Manager sửa `branchId` trong form → 403. |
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
| FR-PRC-04 | Đổi giá chỉ áp dụng cho đơn tạo sau đó; đơn cũ giữ nguyên số tiền đã chốt. | M | Đổi giá rồi mở đơn cũ: `FinalAmount` không đổi. |
| FR-PRC-05 | Trang công khai `/prices` hiển thị bảng giá hiện hành. | S | Guest xem được. |
| FR-TIER-01 | Admin quản lý hạng thẻ: tên duy nhất, `MinPoints`, `DiscountPercent` (0–100), mô tả. Phải có hạng `MinPoints = 0`; `MinPoints` duy nhất; hạng cao hơn không có chiết khấu thấp hơn. | M | Xóa/sửa làm mất hạng gốc → bị chặn. |
| FR-TIER-02 | Đổi ngưỡng/chiết khấu không hạ hạng hồi tố; chỉ đánh giá lại khi khách được cộng/trừ điểm (D-06). | S | Nâng ngưỡng Vàng lên 2.000 → khách đang Vàng 1.600 điểm giữ Vàng đến khi có biến động điểm. |
| FR-SET-01 | Admin xem/sửa 11 tham số `SystemSetting` (tỷ lệ cọc, thời lượng tối thiểu/tối đa, hạn chuyển cọc, ngưỡng hủy miễn phí, ân hạn chuyển khoản…) có kiểm tra kiểu và miền giá trị. | M | Nhập chữ vào ô số → lỗi; tối thiểu > tối đa → lỗi. |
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
| FR-BKG-09 | Chi tiết đơn: chia nhỏ giá theo block, lịch sử thanh toán, lịch sử đổi trạng thái (từ audit). | S | Tổng các block = `OriginalAmount`. |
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
| FR-LIF-03 | Check-in: `Confirmed` → `CheckedIn` trong khoảng [Start − 30′, End] (A-09). | S | Ngoài khoảng → lỗi. |
| FR-LIF-04 | Thu nốt: khi tổng đã thu ≥ `FinalAmount` → `Completed`, đồng thời cộng điểm và xét nâng hạng trong cùng giao dịch (BR-13/15/16). | M | Lỗi giữa chừng → không đổi gì (atomic). |
| FR-LIF-05 | Hủy theo BR-14; tạo RefundRequest, ghi Payment(Refund) sau khi thực trả. | M | Hủy trước 24 giờ → yêu cầu hoàn đúng số tiền đã thu; doanh thu chỉ giảm lúc thực trả. |
| FR-LIF-06 | NoShow tự động hoặc thủ công (BR-23). | S | Cọc không hoàn. |
| FR-LIF-07 | Đổi lịch (UC-21, A-11). | S | Xem UC-21. |
| FR-PAY-01 | Ghi nhận thanh toán tại quầy: phương thức (Tiền mặt/Chuyển khoản), loại (Deposit/Final/Refund), số tiền > 0, không vượt số còn thiếu. | M | Thu vượt → lỗi `PAY_EXCEEDS`. |
| FR-PAY-02 | Chống gửi trùng: nút bị vô hiệu sau khi bấm; request mang `IdempotencyKey`, gửi lại cùng khóa trả kết quả cũ. | M | Bấm đúp / F5 sau POST không sinh hai `Payment`. |
| FR-PAY-03 | Chuyển khoản thủ công tại quầy: nhân viên ghi nhận, nhập mã tham chiếu ngân hàng (tùy chọn). Luồng tự động cho khách online xem 4.12. | S | Mã tham chiếu hiển thị trên chi tiết/hóa đơn. |
| FR-PAY-04 | `Payment` chỉ thêm, không sửa/xóa. Sửa sai bằng bút toán điều chỉnh do Manager trở lên, bắt buộc có lý do và được ghi audit. | M | Không có endpoint sửa/xóa `Payment`. |
| FR-INV-01 | Hóa đơn HTML in được, khổ A5 và biên lai 80 mm: chi nhánh, mã đơn, sân, khung giờ, chi tiết giá, chiết khấu, cọc, đã thu, còn lại, thu ngân, thời điểm in. | M | In thử đúng khổ trên Chrome/Edge. |
| FR-INV-02 | Xem trước trên trang rồi mới in bằng hộp thoại in của trình duyệt. | M | Thanh điều hướng/nút không xuất hiện trên bản in. |
| FR-INV-03 | Tải hóa đơn PDF. | C | – |
| FR-INV-04 | Nhãn "Tạm tính" khi chưa thu đủ, "Đã thanh toán" khi `Completed`; in lại có dấu "BẢN IN LẠI". | S | – |

### 4.8. M8 – Cổng khách hàng
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-POR-01 | Tìm sân trống: chọn chi nhánh, ngày, giờ bắt đầu, thời lượng → danh sách sân thỏa đồng thời BR-01..05 (kể cả Gap Rule), kèm giá, chiết khấu, tiền cọc. | M | Sân sẽ vi phạm Gap Rule không xuất hiện. |
| FR-POR-02 | Khi không còn sân phù hợp, gợi ý tối đa 3 khung giờ gần nhất còn trống. | C | – |
| FR-POR-03 | Đặt online: tạo đơn `Pending`, kênh `Online`; khách chọn "Chuyển khoản ngân hàng (tự động xác nhận)" hoặc "Thanh toán cọc tại quầy"; hiển thị hạn chót (`DepositDeadlineAt`) và đồng hồ đếm ngược. | M | Đơn hiện đúng hạn chót 2 giờ. |
| FR-POR-04 | Lịch sử đơn, lọc theo trạng thái, xem chi tiết. Chỉ thấy đơn của mình; đổi ID sang đơn người khác → 404. | M | Test chống IDOR cho mọi route có `{id}`. |
| FR-POR-05 | Tự hủy đơn theo BR-14; hộp xác nhận nêu rõ số tiền được hoàn hoặc mất. | M | Dưới 24 giờ → cảnh báo mất cọc trước khi xác nhận. |
| FR-POR-06 | Đổi lịch sang ngày/giờ khác (UC-21). | S | – |
| FR-POR-07 | Trang điểm thưởng: huy hiệu hạng, % chiết khấu, thanh tiến trình lên hạng, bảng biến động điểm có phân trang. | M | Số liệu khớp `PointTransactions`. |
| FR-POR-08 | Hồ sơ cá nhân: sửa họ tên, email; đổi SĐT phải qua BR-20. | S | – |
| FR-POR-09 | Nhắc cọc: banner trong ứng dụng; email nếu có SMTP. | C | – |
| FR-POR-10 | Mỗi khách tối đa 3 đơn `Pending` cùng lúc (tham số cấu hình). | S | Đơn thứ 4 bị từ chối kèm hướng dẫn. |

### 4.9. M9 – Hội viên & Khách hàng
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-LOY-01 | Khi đơn `Completed` cộng `⌊Số tiền thực trả / 10.000⌋` điểm (BR-15); mỗi đơn chỉ cộng một lần (idempotent). | M | Hoàn tất lặp không cộng điểm lần hai. |
| FR-LOY-02 | Nâng hạng tức thì cùng giao dịch (BR-16); không tự hạ hạng (A-08). | M | 480 → 520 điểm lên Bạc. |
| FR-LOY-03 | Đơn `Cancelled`/`NoShow` không được cộng điểm; đơn đã cộng điểm bị điều chỉnh giảm/hoàn trả thì ghi `PointTransaction` điểm âm tương ứng (BR-17). | M | Hủy/NoShow không phát sinh điểm; điều chỉnh giảm → có bản ghi điểm âm, `TotalPoints` không âm. |
| FR-LOY-04 | Admin điều chỉnh điểm thủ công (± có lý do, ghi `PointTransaction` và audit). | C | – |
| FR-CUS-01 | Staff/Manager/Admin tạo, sửa, tìm kiếm khách hàng (theo SĐT/tên, gợi ý khi gõ). | M | Gõ 3 ký tự SĐT → ≤ 10 gợi ý. |
| FR-CUS-02 | Xóa mềm hồ sơ (BR-21); không có xóa cứng. | M | Khách đã xóa mềm không chọn được khi đặt mới, lịch sử vẫn xem được. |

### 4.10. M10 – Báo cáo & Thống kê
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-RPT-01 | Bộ lọc: khoảng ngày (Hôm nay, 7 ngày, Tháng này, Tháng trước, Tùy chọn ≤ 366 ngày) và chi nhánh (chỉ Admin). | M | Khoảng quá 366 ngày bị từ chối. |
| FR-RPT-02 | 4 thẻ KPI: Tổng doanh thu, Tổng lượt đặt, Tổng giờ chơi, Tỷ lệ lấp đầy bình quân. | M | Khớp script SQL đối soát. |
| FR-RPT-03 | Biểu đồ cột doanh thu theo ngày. | M | – |
| FR-RPT-04 | Biểu đồ so sánh doanh thu và công suất 3 chi nhánh (chỉ Admin). | M | Manager không thấy biểu đồ này. |
| FR-RPT-05 | Biểu đồ tỷ lệ lấp đầy các sân tốt nhất (top 10). | M | – |
| FR-RPT-06 | Top khách hàng theo số lượt đặt và theo doanh thu (loại hồ sơ "Khách lẻ"). | M | – |
| FR-RPT-07 | Manager luôn bị khóa chi nhánh của mình ở server, không tin tham số từ client. | M | Đổi `branchId` trên URL → bỏ qua/403. |
| FR-RPT-08 | Xuất CSV (bắt buộc) và Excel (tùy chọn) cho từng báo cáo. | M | CSV mở đúng tiếng Việt trong Excel (UTF-8 BOM); chống CSV injection. |
| FR-RPT-09 | Số liệu khớp 100% với truy vấn SQL độc lập. | M | Test đối soát pass. |

### 4.11. M11 – Hệ thống
| ID | Yêu cầu | Ưu tiên | Tiêu chí nghiệm thu |
|---|---|---|---|
| FR-SYS-01 | Audit log: tạo/sửa/hủy đơn, thanh toán, đổi quyền/khóa tài khoản, đổi cấu hình giá/hạng/tham số/tài khoản nhận, đăng nhập thất bại, thao tác đối soát. Lưu ≥ 12 tháng; Admin xem, lọc theo người/hành động/thời gian. | M | Mỗi hành động trên có đúng một bản ghi với người, IP, giá trị cũ/mới. |
| FR-SYS-02 | Tác vụ nền tự hủy đơn Online `Pending` quá hạn cọc (BR-22). | M | Đơn quá hạn chuyển `Cancelled` trong ≤ 2 phút. |
| FR-SYS-03 | Tác vụ nền đánh dấu `NoShow` (BR-23). | S | – |
| FR-SYS-04 | Lệnh dòng lệnh: `--seed-only` (migrate + nạp dữ liệu theo môi trường) và `--verify` (in báo cáo đạt/không đạt từng tiêu chí, mã thoát ≠ 0 khi thất bại). | M | Chạy trên máy mới → đạt toàn bộ tiêu chí. |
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
| FR-BNK-03 | Trang thanh toán hiển thị **mã VietQR động** (đúng số tiền cọc, nội dung = PayRef), ngân hàng/số tài khoản/tên chủ tài khoản, nút sao chép, hạn chót + đồng hồ đếm ngược, lưu ý "giữ nguyên số tiền và nội dung". | M | Quét bằng app ngân hàng thật thấy đúng số tiền và nội dung. |
| FR-BNK-04 | Endpoint webhook: chỉ HTTPS, **xác thực** (khóa API hoặc chữ ký tùy nhà cung cấp), bỏ qua giao dịch tiền ra, chỉ nhận đúng số tài khoản đã cấu hình. | M | Không khóa/sai khóa → 401, không ghi gì. |
| FR-BNK-05 | **Khớp đơn tự động**: trích PayRef trong nội dung (không phân biệt hoa thường, bỏ khoảng trắng/dấu gạch); đơn `Pending` hợp lệ → `Payment(Deposit, BankTransfer)` với `ReferenceCode` = mã tham chiếu ngân hàng; đủ cọc → `Confirmed`. | M | Đơn `Confirmed` ≤ 10 giây (p95) sau khi webhook tới. |
| FR-BNK-06 | **Idempotent**: mỗi giao dịch của nhà cung cấp chỉ xử lý một lần dù webhook gửi lại hay đối soát chạy trùng. | M | Gửi 20 lần cùng một giao dịch → đúng một `Payment`. |
| FR-BNK-07 | **Chuyển thiếu**: ghi nhận phần đã nhận, đơn vẫn `Pending`, trang khách hiển thị "đã nhận X, còn thiếu Y" và hướng dẫn chuyển bổ sung. | M | Hai lần chuyển cộng dồn đủ cọc → `Confirmed`. |
| FR-BNK-08 | **Chuyển thừa**: ghi nhận tối đa đến `FinalAmount`; phần vượt đánh dấu "Thừa" vào hàng đợi đối soát để hoàn tay. | M | Tổng `Payment` không vượt `FinalAmount`. |
| FR-BNK-09 | **Chuyển khi đơn không còn `Pending`**: đơn `Cancelled`/`NoShow`/`Completed` → không hồi sinh đơn, vào hàng đợi "Cần hoàn tiền"; đơn `Confirmed`/`CheckedIn` → "Cần xem lại" (chống thu hai lần). | M | Không có `Payment` mới ở các trường hợp này. |
| FR-BNK-10 | **Không khớp PayRef** (khách sửa nội dung): trạng thái `Unmatched`; Manager/Admin **gán thủ công** vào đơn (bắt buộc lý do, ghi audit) hoặc bỏ qua. | M | Gán tay tạo đúng một `Payment`, đơn cập nhật như tự động. |
| FR-BNK-11 | Màn hình đối soát `/manage/bank-transactions`: lọc theo trạng thái/ngày/chi nhánh; Manager chỉ thấy giao dịch của tài khoản chi nhánh mình; hành động Gán đơn, Bỏ qua, Đánh dấu đã hoàn tiền. | M | Manager không thấy giao dịch chi nhánh khác. |
| FR-BNK-12 | Trang thanh toán của khách **tự cập nhật trạng thái ≤ 5 giây**; xong hiển thị "Đã nhận cọc – đơn đã xác nhận". Lưới lễ tân cập nhật realtime. | M | Chuyển tiền xong, không cần F5 vẫn đổi trạng thái. |
| FR-BNK-13 | **Đối soát định kỳ** (mặc định 5 phút) nếu nhà cung cấp có API liệt kê giao dịch, bù webhook bị lỡ; chạy trùng không tạo thanh toán trùng. | S | Tắt webhook thử nghiệm → giao dịch vẫn được nhận sau tối đa 5 phút. |
| FR-BNK-14 | Tài khoản nhận (ngân hàng, số tài khoản, tên chủ tài khoản) **cấu hình theo chi nhánh**, chỉ Admin sửa, ghi audit; chi nhánh được nhận diện qua số tài khoản trong thông báo. | M | Sửa tài khoản có bản ghi audit. |
| FR-BNK-15 | Hoàn cọc bằng chuyển khoản **thực hiện thủ công**: nhân viên chuyển tiền ngoài hệ thống rồi ghi `Payment(Refund, BankTransfer)` kèm mã tham chiếu (BR-14). | M | Hoàn cọc có mã tham chiếu trong chi tiết đơn. |
| FR-BNK-16 | Nhân viên vẫn ghi nhận chuyển khoản thủ công tại quầy (FR-PAY-01). Nếu sau đó thông báo ngân hàng tới cho đơn đã đủ cọc → "Cần xem lại", không thu hai lần. | M | Không phát sinh `Payment` thứ hai. |
| FR-BNK-17 | Cảnh báo: huy hiệu trên menu (và email nếu có SMTP) khi có giao dịch `Unmatched`/`Excess`/"Cần hoàn tiền" quá 30 phút chưa xử lý. | S | – |
| FR-BNK-18 | Thanh toán **nốt** (`Final`) bằng chuyển khoản tự động trên cổng khách hàng. | C | Ngoài v1.0. |

## 5. Đặc tả use case chi tiết

Các use case dưới đây có rủi ro nghiệp vụ cao nhất. Use case CRUD danh mục theo mẫu chung: danh sách → thêm/sửa → tạm dừng, kèm validate và phân quyền ở mục 4.

### UC-01 – Đăng nhập
| Mục | Nội dung |
|---|---|
| Actor | Guest (trở thành Admin/Manager/Staff/Customer) |
| Tiền điều kiện | Tài khoản tồn tại, `IsActive = true`, không bị khóa tạm |
| Luồng chính | 1) Nhập tên đăng nhập, mật khẩu. 2) Kiểm tra BCrypt. 3) Reset bộ đếm sai. 4) Tạo phiên chứa Id, Role, BranchId, CustomerId. 5) Chuyển trang đích theo vai trò (hoặc `returnUrl` nội bộ). |
| Luồng thay thế | Tài khoản bắt buộc đổi mật khẩu → chuyển trang đổi mật khẩu trước. |
| Ngoại lệ | Sai thông tin: tăng bộ đếm, ghi audit, thông báo chung. Sai 5 lần: khóa 15 phút (`AUTH_LOCKED`). Tài khoản ngưng: thông báo chung (không nói "đã bị khóa"). |
| Hậu điều kiện | Cookie phiên `HttpOnly; Secure; SameSite=Lax`. |

### UC-12 – Đặt sân tại quầy
| Mục | Nội dung |
|---|---|
| Actor | Staff (chính), Manager, Admin |
| Tiền điều kiện | Đã đăng nhập; chi nhánh và sân đang hoạt động |
| Luồng chính | 1) Nhấp ô trống trên lưới, khung đặt sân mở, điền sẵn sân/ngày/giờ. 2) Chọn giờ kết thúc. 3) Tìm/tạo nhanh khách. 4) Giá xem trước cập nhật (giá gốc, chiết khấu hạng, cọc). 5) Bấm "Tạo đơn". 6) Server kiểm BR-01..05 trong giao dịch Serializable. 7) Tạo đơn `Pending`, sinh mã `BK…`, tính các số tiền. 8) Ghi audit, phát realtime. 9) Khung chuyển sang chi tiết đơn với nút "Thu cọc". |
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
| Luồng chính | 1) Chọn khách, sân, thứ, giờ, ngày bắt đầu. 2) Sinh 4 ngày ứng viên. 3) Mỗi ngày kiểm BR-01..05 độc lập. 4) Tạo `FixedSchedule` + đơn cho tuần hợp lệ (`Pending`, `Fixed`). 5) Hiển thị kết quả từng tuần. |
| Luồng thay thế | Cả 4 tuần xung đột → không tạo, báo `FIX_ALL_CONFLICT`. |
| Ngoại lệ | Đã có lịch cố định cùng sân/thứ/giờ còn hiệu lực → từ chối. |
| Hậu điều kiện | Toàn bộ trong một giao dịch; chạy lại không sinh trùng. |

### UC-16 – Ghi nhận tiền cọc / duyệt đơn (tại quầy)
| Mục | Nội dung |
|---|---|
| Tiền điều kiện | Đơn `Pending` |
| Luồng chính | 1) Mở đơn. 2) Chọn phương thức, nhập số tiền (mặc định = `DepositAmount`), mã tham chiếu CK (tùy chọn). 3) Xác nhận → `Payment(Deposit)`. 4) Tổng đã thu ≥ `DepositAmount` → `Confirmed`. 5) Audit, realtime. |
| Ngoại lệ | Đơn không còn `Pending` (`BKG_INVALID_STATE`); số tiền ≤ 0 hoặc vượt `FinalAmount` (`PAY_EXCEEDS`); gửi trùng (trả kết quả cũ nhờ `IdempotencyKey`). |
| Quy tắc | BR-11, BR-12 |

### UC-18 – Thu tiền nốt và hoàn tất
| Mục | Nội dung |
|---|---|
| Tiền điều kiện | Đơn `CheckedIn` |
| Luồng chính | 1) Xem số còn thiếu = `FinalAmount − đã thu`. 2) Nhập thanh toán `Final`. 3) Đủ → `Completed`. 4) Cùng giao dịch: cộng điểm `⌊PaidAmount / 10.000⌋`, ghi `PointTransaction`, xét nâng hạng. 5) Gợi ý in hóa đơn. |
| Ngoại lệ | Thiếu tiền: giữ `CheckedIn`; lỗi bất kỳ: rollback toàn bộ. |
| Quy tắc | BR-13, 15, 16 |

### UC-20 – Hủy đơn và hoàn cọc
| Mục | Nội dung |
|---|---|
| Actor | Staff/Manager/Admin (đơn trong phạm vi chi nhánh); Customer (chỉ đơn của mình) |
| Tiền điều kiện | Đơn `Pending` hoặc `Confirmed`; chưa check-in |
| Luồng chính | 1) Chọn "Hủy". 2) Tính `giờ còn lại = StartTime − bây giờ`. 3) Hiển thị kết quả dự kiến: ≥ 24 giờ → hoàn 100% cọc đã thu; < 24 giờ → mất cọc. 4) Xác nhận (lý do bắt buộc với nhân viên). 5) Đơn → `Cancelled`, ghi `CancelledAt`, `CancelReason`. 6) Nếu hoàn: tạo RefundRequest; nhân viên thực trả ngoài hệ thống rồi xác nhận để ghi Payment(Refund), không tự chuyển tiền. 7) Giải phóng ô sân (realtime). |
| Ngoại lệ | Đơn `CheckedIn/Completed/NoShow` → `BKG_INVALID_STATE`; Customer hủy đơn người khác → 404. |
| Quy tắc | BR-14, BR-17, BR-19 |

### UC-21 – Đổi lịch chơi (A-11)
| Mục | Nội dung |
|---|---|
| Tiền điều kiện | Đơn `Pending`/`Confirmed`, còn ≥ 24 giờ so với giờ chơi cũ |
| Luồng chính | 1) Chọn khung mới (cùng thời lượng, cùng chi nhánh). 2) Kiểm BR-01..05 cho khung mới (loại chính đơn này khỏi phép kiểm trùng). 3) Định giá lại; cọc mới `D'`. 4) `D' ≤ đã cọc`: chuyển/giữ `Confirmed`, phần dư tính trước vào thanh toán cuối. `D' > đã cọc`: về/giữ `Pending` với hạn cọc mới, yêu cầu bù cọc. 5) Audit, cập nhật lưới. |
| Ngoại lệ | Khung mới vi phạm BR-01..05; quá 24 giờ. |

### UC-24 – Đặt sân trực tuyến
| Mục | Nội dung |
|---|---|
| Actor | Customer |
| Luồng chính | 1) Chọn chi nhánh, ngày, giờ, thời lượng (UC-23). 2) Chọn sân trống, xem giá/cọc. 3) Xác nhận đặt và chọn phương thức cọc. 4) Hệ thống tạo đơn `Pending`, `Channel = Online` trong giao dịch Serializable. 5a) Chọn chuyển khoản → UC-32. 5b) Chọn thanh toán tại quầy → trang xác nhận với mã đơn, số cọc, hạn chót. |
| Ngoại lệ | Sân vừa bị đặt (quay lại danh sách, làm mới); đã đủ 3 đơn `Pending`; hồ sơ bị khóa. |
| Hậu điều kiện | Nếu quá hạn cọc: UC-29 tự hủy. |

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
| Kích hoạt | Nhà cung cấp gửi `POST` tới endpoint webhook |
| Luồng chính | 1) Xác thực yêu cầu. 2) **Lưu giao dịch trước**, chống trùng theo (nhà cung cấp, mã giao dịch). 3) Bỏ qua tiền ra/sai tài khoản. 4) Trích PayRef, khóa đơn, áp bảng quyết định BR-24. 5) Ghi `Payment`, cập nhật đơn, audit. 6) Phát tín hiệu realtime. 7) Trả `2xx`. |
| Ngoại lệ | Lỗi tạm thời (DB, khóa) → `5xx` để nhà cung cấp gửi lại; sai xác thực → `401`; định dạng sai → `400`. Trường hợp nghiệp vụ không khớp **không** trả lỗi mà lưu để đối soát. |

### UC-34 – Đối soát giao dịch ngân hàng (Manager/Admin)
Mở `/manage/bank-transactions` → chọn giao dịch `Unmatched`/`Excess`/"Cần xem lại"/"Cần hoàn tiền" → **Gán vào đơn** (tìm theo mã đơn/SĐT, bắt buộc lý do; áp lại BR-24), **Bỏ qua** (lý do) hoặc **Đánh dấu đã hoàn tiền** (nhập mã tham chiếu chuyển hoàn). Mọi thao tác ghi audit.

### UC-35 – Cấu hình tài khoản nhận tiền (Admin)
Nhập ngân hàng, số tài khoản, tên chủ tài khoản cho từng chi nhánh; hệ thống kiểm tra định dạng và khuyến nghị chuyển thử khoản nhỏ để xác minh luồng trước khi bật.

## 6. Quy tắc nghiệp vụ

### 6.1. Danh mục quy tắc (BR)
| Mã | Quy tắc | Công thức/Điều kiện | Mã lỗi |
|---|---|---|---|
| BR-01 | Giờ hoạt động 06:00–24:00; giờ bắt đầu/kết thúc ở phút `:00` hoặc `:30`, giây = 0 | `06:00 ≤ Start`, `End ≤ 24:00`, `phút ∈ {0,30}` | `BKG_OUTSIDE_HOURS`, `BKG_INVALID_MINUTE` |
| BR-02 | Thời lượng đặt | `60 ≤ (End−Start) ≤ 240` phút (đọc từ cấu hình) | `BKG_DURATION_MIN/MAX` |
| BR-03 | Chống trùng lịch trên cùng sân (bỏ qua đơn `Cancelled`) | `Start < e.End ∧ e.Start < End` | `BKG_OVERLAP` |
| BR-04 | Gap Rule: không để khoảng trống **đúng 30 phút** giữa các đơn, hoặc giữa đơn với 06:00/24:00 | Xem 6.3 | `BKG_GAP_30` |
| BR-05 | Không đặt lùi quá khứ; walk-in làm tròn xuống mốc 30′ | Đặt trước: `Start ≥ bây giờ`. Walk-in: `Start = ⌊bây giờ / 30′⌋ × 30′` | `BKG_PAST` |
| BR-06 | Giao dịch đặt sân cô lập Serializable, không để hai người cùng chiếm một ô; đổi trạng thái đơn dùng khóa lạc quan | Xem SDS mục 9 | `BKG_CONCURRENCY` |
| BR-07 | Tính giá từng block 30′ khi đặt vắt qua nhiều khung giá | `Σ block (PricePerHour / 2)` | `PRC_NOT_COVERED` |
| BR-08 | Loại ngày | T2–T6 = Weekday; T7–CN = Weekend (theo ngày của `Start`) | – |
| BR-09 | Chiết khấu hạng hội viên trên tổng tiền giờ, trước khi tính cọc | `Final = Original × (1 − %/100)` | – |
| BR-10 | Bảng giá cùng loại ngày không chồng lấn và phủ kín 360→1440 | Sắp theo `StartMinute`: `r[0].Start=360`, `r[i].Start = r[i−1].End`, `r[last].End=1440` | `PRC_NOT_COVERED`, `PRC_OVERLAP` |
| BR-11 | Tiền cọc 30% làm tròn lên bội số 1.000 ₫ | `Deposit = min(Final, ⌈Final × 30% / 1000⌉ × 1000)` | – |
| BR-12 | Thanh toán tiền mặt/chuyển khoản; nộp đủ cọc → `Confirmed` | `ΣDeposit ≥ DepositAmount` | `PAY_EXCEEDS`, `PAY_INVALID_STATE` |
| BR-13 | Thu nốt đủ → `Completed` | `ΣDeposit + ΣFinal ≥ FinalAmount` | – |
| BR-14 | Hủy ≥ 24 giờ: yêu cầu hoàn toàn bộ tiền đã thu; < 24 giờ: giữ tối đa tiền cọc yêu cầu, hoàn phần trả trước vượt cọc | `Start − bây giờ ≥ FreeCancelHours` | `BKG_INVALID_STATE` |
| BR-15 | Tích điểm khi `Completed` | `⌊PaidAmount / 10.000⌋` | – |
| BR-16 | Tự nâng hạng trong cùng giao dịch | Hạng cao nhất có `MinPoints ≤ TotalPoints` (không hạ – A-08) | – |
| BR-17 | Không cộng điểm khi Hủy/NoShow; ghi điểm âm khi điều chỉnh | Đơn `Cancelled`/`NoShow` không cộng điểm. Đơn đã cộng điểm mà bị điều chỉnh giảm/hoàn trả → tự ghi `PointTransaction` điểm âm tương ứng (`TotalPoints` không âm) | – |
| BR-18 | Lịch cố định sinh 4 tuần, mỗi tuần kiểm BR-01..05 | – | `FIX_ALL_CONFLICT` |
| BR-19 | Hủy lịch cố định: hủy đơn tương lai chưa chơi, giữ đơn quá khứ | – | – |
| BR-20 | Số điện thoại khách duy nhất | `UNIQUE(PhoneNumber)` (kể cả hồ sơ xóa mềm) | `CUS_PHONE_DUP` |
| BR-21 | Xóa mềm khách hàng | `IsActive = false`, cấm `DELETE` | – |
| BR-22 | Tự hủy đơn **Online** `Pending` quá hạn cọc | `now >= HoldExpiresAt` → `Cancelled` ("Quá hạn cọc"). Đơn đã nhận một phần tiền được đưa vào hàng đợi xử lý và giải phóng sân khi hết hạn hiệu lực; tạo yêu cầu hoàn phần đã thu theo chính sách quá hạn | – |
| BR-23 | Tự đánh dấu vắng mặt | Đơn `Confirmed` chưa check-in, `now > Start + NoShowGraceMinutes` (mặc định 30) → `NoShow`, không hoàn cọc | – |
| BR-24 | Ghi nhận chuyển khoản tự động cho đơn online theo PayRef; số tiền và đơn **chỉ lấy từ thông báo đã xác thực** của nhà cung cấp | Bảng quyết định 6.4 | – |

### 6.2. Máy trạng thái của đơn
```
            cọc đủ (UC-16/32)             check-in (UC-17)              thu đủ (UC-18)
 Pending ─────────────────▶ Confirmed ─────────────────▶ CheckedIn ───────────────▶ Completed
    │                           │  │
    │ hủy / quá hạn cọc         │  └── BR-23 ─▶ NoShow
    └──────────▶ Cancelled ◀────┘ hủy (UC-20)

 Walk-in: tạo mới → CheckedIn (bỏ qua Pending/Confirmed)
```
| Từ | Sang | Kích hoạt | Ai | Điều kiện | Tác động kèm theo |
|---|---|---|---|---|---|
| (mới) | Pending | Tạo đơn trước | Staff/Manager/Admin/Customer | BR-01..06 | Sinh mã, tính giá |
| (mới) | CheckedIn | Walk-in | Staff/Manager/Admin | BR-01..05 | `BookingType = WalkIn` |
| Pending | Confirmed | Cọc đủ (tay hoặc webhook) | Staff/Manager/Admin/Hệ thống | `ΣDeposit ≥ DepositAmount` | `Payment(Deposit)` |
| Pending | Cancelled | Hủy / quá hạn cọc | Staff/Manager/Admin/Customer/Hệ thống | – | RefundRequest theo BR-14 nếu đã thu một phần |
| Confirmed | Pending | Đổi lịch | Chủ đơn hoặc Operations có quyền | Cọc mới vượt tiền đã thu | Cập nhật hạn cọc |
| Confirmed | CheckedIn | Check-in | Staff/Manager/Admin | [Start−30′, End] | – |
| Confirmed | Cancelled | Hủy | Staff/Manager/Admin/Customer | BR-14 | RefundRequest theo BR-14 |
| Confirmed | NoShow | Quá giờ chưa đến | Hệ thống / Staff | BR-23 | Mất cọc |
| CheckedIn | Completed | Thu đủ | Staff/Manager/Admin | `ΣPaid ≥ FinalAmount` | Cộng điểm, nâng hạng |
| Trạng thái khác | – | – | – | **Cấm** | `BKG_INVALID_STATE` |

Trạng thái cuối: `Completed`, `Cancelled`, `NoShow`.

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
| Tình huống | Điều kiện | Kết quả |
|---|---|---|
| Đủ hoặc vượt cọc | Đơn `Pending`; tổng đã thu + số nhận ≥ `DepositAmount` | `Payment(Deposit)` = `min(số nhận, FinalAmount − đã thu)`; đơn `Confirmed`; phần vượt → giao dịch `Excess` |
| Thiếu cọc | Đơn `Pending`; tổng < `DepositAmount` | `Payment(Deposit)` một phần; đơn vẫn `Pending`; giao dịch `Partial` |
| Đơn đã có cọc | `Confirmed`/`CheckedIn` | Không tạo `Payment`; `NeedsReview` |
| Đơn không còn hiệu lực | `Cancelled`/`NoShow`/`Completed` | Không tạo `Payment`; `LateOrInvalid` (cần hoàn tiền) |
| Không có PayRef, hoặc PayRef thuộc chi nhánh khác | – | `Unmatched` |
| Tiền ra, sai tài khoản nhận | – | `Ignored` |
| Trùng mã giao dịch | – | `Duplicate`, phản hồi `2xx` |

## 7. Yêu cầu dữ liệu

### 7.1. Ràng buộc toàn vẹn bắt buộc
| Mã | Ràng buộc |
|---|---|
| DC-01 | `Users.Username` duy nhất (không phân biệt hoa thường). `BranchId` bắt buộc với Manager/Staff, `NULL` với Admin/Customer (CHECK). |
| DC-02 | `Courts`: `UNIQUE(BranchId, Name)`. |
| DC-03 | `Customers.PhoneNumber` duy nhất; `Customers.UserId` duy nhất khi khác NULL. |
| DC-04 | `PriceRules`: `CHECK (StartMinute >= 0 AND EndMinute <= 1440 AND StartMinute < EndMinute)`. |
| DC-05 | `Bookings.BookingCode` duy nhất; `EndTime > StartTime`; `FinalAmount ≥ 0`, `0 ≤ DepositAmount ≤ FinalAmount`, `PaidAmount ≥ 0`; `PayRef` duy nhất khi khác NULL. |
| DC-06 | `Status`, `BookingType`, `Channel`, `PaymentMethod`, `PaymentType`, `DayType`, `Role` chỉ nhận giá trị thuộc tập định nghĩa. |
| DC-07 | `Payments`: chỉ thêm; `Amount > 0`; `Refund` không vượt số tiền đã thu chưa hoàn; hoàn tiền chưa ghi nhận vào booking không tạo Payment. |
| DC-08 | `PointTransactions`: tối đa một bản ghi **cộng** điểm cho mỗi `BookingId` (chỉ mục duy nhất có điều kiện `Points > 0`); bản ghi điểm âm (BR-17) không bị ràng buộc này. |
| DC-09 | Không xóa cứng `Customers`, `Branches`, `Bookings`, `Payments`, `BankTransactions` (thu hồi quyền `DELETE` của tài khoản ứng dụng). |
| DC-10 | Mọi khóa ngoại dùng `ON DELETE NO ACTION`. |
| DC-11 | `BankTransactions`: `UNIQUE(Provider, ProviderTxnId)`; mọi thông báo hợp lệ được lưu **trước** khi xử lý. |

### 7.2. Thực thể và cột bổ sung theo yêu cầu vận hành web
| Đối tượng | Cột/nội dung | Lý do |
|---|---|---|
| `Bookings` | `Channel` (Counter/Online/System), `CreatedAt`, `CreatedByUserId`, `UpdatedAt`, `CancelledAt`, `CancelReason`, `PayRef`, `RowVersion` | Hạn cọc (BR-22), khóa lạc quan, truy vết, khớp chuyển khoản |
| `Users` | `FailedLoginCount`, `LockoutEnd`, `LastLoginAt`, `MustChangePassword`, `SecurityStamp`, `CreatedAt` | Khóa tạm, đổi mật khẩu bắt buộc, vô hiệu phiên |
| `Payments` | `CreatedByUserId`, `IdempotencyKey`, `ReferenceCode`, `BankTransactionId` | Chống ghi trùng, đối soát chuyển khoản |
| `Branches` | `BankName`, `BankBin`, `BankAccountNumber`, `BankAccountName` | Tài khoản nhận tiền theo chi nhánh |
| `BankTransactions` | Nhà cung cấp, mã giao dịch, số tiền, nội dung, trạng thái đối soát, đơn/khoản thu liên quan | Lưu mọi thông báo ngân hàng, hàng đợi đối soát |
| `AuditLogs` | Người, hành động, đối tượng, giá trị cũ/mới, IP, `CorrelationId`, thời điểm | FR-SYS-01 |
| `DataProtectionKeys` | Khóa mã hóa cookie/token | Giữ phiên khi khởi động lại |
| `SystemSettings` | `NoShowGraceMinutes`, `MaxPendingPerCustomer`, `LoginMaxAttempts`, `LoginLockoutMinutes`, `BankTransferGraceMinutes` | BR-23, FR-POR-10, FR-AUTH-03, BR-22 |

### 7.3. Lưu trữ, sao lưu, bảo vệ dữ liệu
- **Quy mô**: tối đa ≈ 18 sân × 18 giờ/ngày; dưới 150.000 đơn/năm. SQL Server Express đủ dùng; khuyến nghị bản Standard khi chạy thật 3 chi nhánh.
- **Lưu giữ**: giao dịch tài chính, giao dịch ngân hàng và audit log ≥ 12 tháng (đối chiếu quy định kế toán hiện hành).
- **Dữ liệu cá nhân** (họ tên, SĐT, email): thu thập mức cần thiết; ẩn danh hóa thay vì xóa cứng để không phá chứng từ.
- **Sao lưu**: full hằng ngày, log giao dịch mỗi 15 phút; kiểm thử khôi phục mỗi quý.

## 8. Yêu cầu giao diện ngoài

### 8.1. Danh mục màn hình
| Màn hình | Đường dẫn | Vai trò | Ghi chú |
|---|---|---|---|
| Trang chủ, chi nhánh | `/` | Guest, tất cả | Công khai |
| Bảng giá công khai | `/prices` | Guest, tất cả | Công khai |
| Đăng nhập / Đăng ký | `/account/login`, `/account/register` | Guest | Giới hạn tần suất |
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
| Tìm sân trống | `/portal/search` | Customer | – |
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
| SMTP (tùy chọn) | Email nhắc cọc/đặt lại mật khẩu/cảnh báo đối soát; tắt được bằng cấu hình |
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
| NFR-SEC-07 | Giới hạn tần suất: đăng nhập 10 lần/phút/IP; đăng ký 5 lần/giờ/IP; API đặt sân 30 lần/phút/người dùng; webhook có nhóm riêng. | A07, A04 |
| NFR-SEC-08 | Tiêu đề bảo mật: HSTS, `X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`, `frame-ancestors 'none'`. | A05 |
| NFR-SEC-09 | Bí mật (chuỗi kết nối, khóa webhook, mật khẩu SMTP) nằm ngoài mã nguồn: biến môi trường/User Secrets/kho khóa. | A02, A05 |
| NFR-SEC-10 | Không dùng mật khẩu mặc định ở Production; dữ liệu mẫu và mật khẩu `123456` chỉ nạp ở Development/Staging. | A07 |
| NFR-SEC-11 | Không ghi log mật khẩu, token, khóa webhook; che bớt SĐT/email và nội dung chuyển khoản. | A09 |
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
| NFR-MNT-01 | Bộ test nghiệp vụ theo RTM xanh (213 test cũ nếu có); thêm test tích hợp, bảo mật, đồng thời. |
| NFR-MNT-02 | Độ phủ dòng tầng Application ≥ 85%; mỗi BR có ít nhất một test dương và một test âm. |
| NFR-MNT-03 | Kiến trúc phân tầng kiểm bằng test tự động: Domain/Application không tham chiếu ASP.NET Core hay EF Core. |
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
| 12 | Hủy đơn / hoàn cọc | ✔ | ✔ | ✔ | ✔ (đơn của mình) | Customer: chỉ đơn của mình |
| 13 | Cổng khách hàng (đặt online, chuyển khoản, điểm) | ✖ | ✖ | ✖ | ✔ | Dữ liệu của chính mình |
| 14 | Báo cáo | ✔ | ✔ | ✖ | ✖ | Manager: chi nhánh mình |
| 15 | Cấu hình tham số hệ thống | ✔ | ✖ | ✖ | ✖ | Toàn hệ thống |
| 16 | Nhật ký hoạt động | ✔ | ✖ | ✖ | ✖ | Toàn hệ thống |
| 17 | Quản lý hồ sơ khách hàng | ✔ | ✔ | ✔ | Chỉ hồ sơ mình | Theo chi nhánh phát sinh đơn |
| 18 | Đối soát giao dịch ngân hàng | ✔ | ✔ | ✖ | ✖ | Manager: chi nhánh mình |
| 19 | Cấu hình tài khoản nhận tiền | ✔ | ✖ | ✖ | ✖ | Toàn hệ thống |

Quy tắc chung: Manager không tạo/sửa/khóa Admin hoặc Manager khác; không ai tự nâng quyền cho mình; mọi từ chối quyền được ghi audit.

## 11. Ma trận truy vết yêu cầu (RTM)
| Nhóm yêu cầu | Chức năng | Thiết kế (SDS) | Kiểm thử chính |
|---|---|---|---|
| Xác thực, tài khoản | FR-AUTH-01…12 | SDS 8.1–8.3 | `AuthFlowTests`, `LockoutTests` |
| Chi nhánh, sân | FR-BC-01…06 | SDS 5, 6.4, 7.1 | `BranchCourtServiceTests` |
| Nhân sự | FR-USR-01…06 | SDS 6.4, 8.4 | `UserScopeTests` |
| Giá, hạng thẻ, cấu hình | FR-PRC, FR-TIER, FR-SET | SDS 6.3, 7.5 | `PricingAndTierServiceTests` |
| Lịch sân | FR-SCH-01…11 | SDS 7.4, 10.2 | `ScheduleApiTests`, E2E |
| Đặt sân, lịch cố định | FR-BKG, FR-FIX | SDS 6.2, 6.5, 9 | `BookingServiceTests`, `ConcurrencyTests` |
| Vòng đời, thanh toán, hóa đơn | FR-LIF, FR-PAY, FR-INV | SDS 6.6, 9.4, 12 | `PaymentTests`, `IdempotencyTests` |
| Cổng khách hàng | FR-POR-01…10 | SDS 7.6 | `CustomerAccessSecurityTests`, E2E |
| Hội viên, khách hàng | FR-LOY, FR-CUS | SDS 6.7 | `LoyaltyTests` |
| Báo cáo | FR-RPT-01…09 | SDS 11 | `ReportServiceTests` (đối soát SQL) |
| Hệ thống | FR-SYS-01…06 | SDS 10, 13, 14 | Worker tests, chạy `--verify` trong CI |
| Chuyển khoản tự động | FR-BNK-01…18, BR-24 | SDS 18 | `BankReconciliationTests`, `BankWebhookSecurityTests`, UAT-15…21 |
| Phân quyền | NFR-SEC-01, mục 10 | SDS 8.4 | `AuthorizationMatrixTests` |
| Kiến trúc, chất lượng mã | NFR-MNT-03, NFR-PERF-06 | SDS 3.3, 15 | `ArchitectureTests`, `QueryCountTests` |

## 12. Tiêu chí nghiệm thu

### 12.1. Kịch bản UAT bắt buộc
| # | Kịch bản | Kết quả mong đợi |
|---|---|---|
| UAT-01 | `staff1_1` đặt sân Cầu Giấy 16:30–18:30 thứ Tư cho `customer1` | Giá và cọc khớp ví dụ 6.3 (theo bảng giá seed); ô sân hiện ngay trên máy lễ tân thứ hai |
| UAT-02 | Hai lễ tân cùng đặt ô 10:00–11:00 sân 1 trong cùng giây | Đúng một thành công; người còn lại thấy thông báo xung đột, lưới được làm mới |
| UAT-03 | Đặt 09:30–10:30 khi sân có đơn 08:00–09:00 và 11:00–12:00 | Bị từ chối `BKG_GAP_30` |
| UAT-04 | `customer3` đặt online, chọn thanh toán tại quầy, không cọc | Sau 2 giờ đơn tự `Cancelled` ("Quá hạn cọc"), ô sân được giải phóng |
| UAT-05 | Hủy đơn đã cọc trước 24 giờ / sau 24 giờ | Lần đầu tạo yêu cầu hoàn 100%; Refund chỉ sau thực trả; lần sau giữ tối đa cọc |
| UAT-06 | Hoàn tất đơn khiến khách vượt 500 điểm | Điểm cộng đúng, hạng lên Bạc ngay, hiển thị ở cổng khách |
| UAT-07 | `manager1` mở `/ops/schedule?branchId=2` và `/reports?branchId=2` | 403 hoặc dữ liệu vẫn chỉ của chi nhánh 1 |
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
| UAT-18 | Chuyển sai nội dung | `Unmatched`; Manager gán tay → đơn `Confirmed` |
| UAT-19 | Chuyển sau khi đơn bị tự hủy | Không hồi sinh đơn; vào hàng đợi "Cần hoàn tiền" |
| UAT-20 | Nhà cung cấp gửi lại cùng giao dịch 20 lần; gọi webhook không/sai khóa | Đúng một `Payment`; yêu cầu sai khóa nhận 401 |
| UAT-21 | Tắt webhook, chuyển khoản, chờ đối soát định kỳ | Đơn được xác nhận trong ≤ 5 phút |
| UAT-22 | Hủy đơn Hoàn tất/NoShow; điều chỉnh giảm đơn đã cộng điểm | Không cộng điểm khi Hủy/NoShow; điều chỉnh giảm → có bản ghi điểm âm |

### 12.2. Định nghĩa hoàn thành (DoD)
v1.0 đạt khi: (1) toàn bộ yêu cầu mức M được triển khai và có test; (2) 30 kịch bản UAT (22 gốc + 8 bổ sung) đạt; (3) toàn bộ test nghiệp vụ hiện có và test mới xanh trong CI; (4) kiểm thử đồng thời NFR-REL-03 đạt trên SQL Server thật; (5) không còn lỗ hổng mức Cao/Nghiêm trọng theo quét tự động và rà soát OWASP Top 10; (6) đã chạy thử luồng chuyển khoản bằng giao dịch thật số tiền nhỏ; (7) có tài liệu vận hành và chạy được `--seed-only`, `--verify` trên máy sạch.

## 13. Điểm cần chốt và rủi ro

### 13.1. Điểm cần chốt (D)
| Mã | Nội dung | Mặc định đề xuất |
|---|---|---|
| D-01 | Nhà cung cấp thông báo chuyển khoản (SePay, Casso, payOS…), phí và điều kiện liên kết tài khoản | Thiết kế theo interface để đổi được; chốt trước Sprint 4 |
| D-02 | Tài khoản nhận tiền riêng từng chi nhánh hay dùng chung | Riêng từng chi nhánh (dùng chung vẫn được: PayRef xác định đơn) |
| D-03 | Chính sách xử lý tiền thừa/tiền về muộn (hoàn bao lâu, ai duyệt) | Manager hoàn thủ công trong ngày làm việc kế tiếp, ghi mã tham chiếu |
| D-04 | Định nghĩa "doanh thu" trong báo cáo | Tiền thực thu (A-10) |
| D-05 | Quy tắc đổi lịch chơi | Theo UC-21 / A-11 |
| D-06 | Khi điểm bị trừ (BR-17), hạng thẻ có tự hạ không | Không hạ (A-08) |
| D-07 | BR-22 có áp dụng cho đơn đặt tại quầy không | Chỉ đơn Online |
| D-08 | Danh sách đủ 11 tham số `SystemSettings` | Theo seeder; thêm các khóa ở mục 7.2 |
| D-09 | Nhân viên có được ghi đè chính sách hoàn cọc ngoại lệ không | Chỉ Manager trở lên, bắt buộc lý do, ghi audit |
| D-10 | Số tài khoản seed và dữ liệu mẫu cuối cùng | 11 tài khoản + hồ sơ "Khách lẻ" |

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
| `CUS_PHONE_DUP` | Số điện thoại đã tồn tại trong hệ thống. | BR-20 |
| `AUTH_INVALID` | Tên đăng nhập hoặc mật khẩu không đúng. | FR-AUTH-01 |
| `AUTH_LOCKED` | Tài khoản tạm khóa do đăng nhập sai nhiều lần. Thử lại sau {minutes} phút. | FR-AUTH-03 |
| `RATE_LIMITED` | Bạn thao tác quá nhanh, vui lòng thử lại sau ít phút. | NFR-SEC-07 |
| `BNK_UNMATCHED` | (Nội bộ) Giao dịch chưa khớp đơn nào, chờ đối soát. | BR-24 |
| `VAL_REQUIRED`, `VAL_FORMAT` | Trường {field} là bắt buộc / không đúng định dạng. | Chung |

## Phụ lục B. Quy tắc làm rõ v2.1 (đề xuất cần duyệt)

Các quy định dưới đây cụ thể hóa BR/FR hiện có; nếu nội dung cũ khác, phụ lục này là nội dung đề xuất thay thế, không được tự động coi là đã duyệt.

| ID | Quy định và nghiệm thu |
|---|---|
| AZ-R01 / BR-03/04 | Customer được đặt tại mọi chi nhánh hoạt động, chỉ cho chính mình; lịch mới/đổi lịch kiểm overlap + gap. Hủy được phép dù tạo gap 30 phút. |
| AZ-R02 / BR-11/12/13 | Final làm tròn VND AwayFromZero; cọc = min(Final, ceil(Final*p/100/1000)*1000). Cọc 0 xác nhận không sinh Payment; CheckedIn đã đủ tiền hoàn tất không sinh Payment 0. |
| AZ-R03 / BR-22 | Online đặt trước tối thiểu 30 phút; DepositDeadlineAt=min(now+2h, StartTime); HoldExpiresAt=min(StartTime, DepositDeadlineAt+10p nếu có PayRef). Quá hạn hiệu lực giải phóng sân cả khi cọc một phần, tạo yêu cầu hoàn toàn bộ số đã thu; webhook đến sau hạn không hồi sinh đơn. Ân hạn chỉ nhận giao dịch có TransactionTime <= DepositDeadlineAt. |
| AZ-R04 / BR-14 | Hủy tự nguyện trước >=24h hoàn tất cả đã thu; dưới 24h chỉ giữ tối đa DepositAmount, hoàn phần dư. Yêu cầu hoàn không phải giao dịch thực trả. Manager/Admin xác nhận thực trả có tham chiếu, chống trùng. |
| AZ-R05 / UC-21 | Đổi lịch cùng chi nhánh, thời lượng, trước >=24h; tính lại giá/snapshot và hạn cọc. Nếu đã thu vượt Final mới, tạo yêu cầu hoàn chênh lệch; không ghi Refund trước khi thực trả. Không tự gia hạn lịch cố định. |
| AZ-R06 / BR-17 | Điểm mục tiêu = floor(tiền đủ điều kiện thực trả/10000); trừ chênh lệch so với điểm ròng đã cấp cho đơn khi điều chỉnh giảm, không trừ theo từng khoản làm tròn riêng. Không hạ hạng. Khách lẻ không tích điểm. |
| AZ-R07 / BR-24 | AZ + 8 ký tự ngẫu nhiên không mơ hồ, unique, không PII; từ chối nội dung nhiều mã khác nhau. Mỗi tài khoản nhận chỉ thuộc một chi nhánh; giao dịch chưa hạch toán không tạo Refund Payment khi hoàn. |
| AZ-R08 / BR-06 | Mọi đường thay đổi lịch, trạng thái và tiền kiểm tra quyền/trạng thái trong transaction; cùng khách tối đa 3 Pending online kể cả đặt song song. |
| AZ-R09 / FR-SCH/INV | Snapshot giá theo block lưu cùng đơn; hóa đơn cũ không tính lại từ bảng giá hiện hành. |
| AZ-R10 / FR-SET | 10 khóa gốc, thêm MinOnlineLeadMinutes=30; MinDurationMinutes cố định 60 trong v1.0 để phù hợp Gap Rule, MaxDurationMinutes là bội số 30 và <=1080. |
| AZ-R11 / BR-23 | NoShow khi now > Start+grace, check-in chỉ khi chưa quá mốc này và chưa hết giờ; worker và check-in khóa cùng đơn. |
| AZ-R12 / FR-AUTH | Seed mẫu 123456 chỉ ở Development hoặc staging cô lập có bảo vệ; không công khai staging chứa thông tin thật. |

### UAT bổ sung
| ID | Kịch bản | Kỳ vọng |
|---|---|---|
| UAT-23 | Customer đặt sân khác chi nhánh; giả customerId | Thành công cho chính mình, không truy cập khách khác |
| UAT-24 | Hủy đơn đã trả đủ trước/sau 24h | Yêu cầu hoàn đúng, doanh thu chưa giảm cho đến thực trả |
| UAT-25 | Cọc 0 hoặc đã trả đủ | Xác nhận/hoàn tất không sinh Payment 0 |
| UAT-26 | Cọc thiếu quá hạn và webhook cạnh tranh worker | Không hồi sinh, không sai tiền, tạo hàng đợi hoàn |
| UAT-27 | Hai lần hoàn nhỏ làm vượt ngưỡng 10.000 | Điểm ròng đúng công thức |
| UAT-28 | Đổi lịch tăng/giảm giá; đổi bảng giá | Trạng thái/hạn cọc đúng, snapshot lịch sử không đổi ngoài lần đổi lịch được audit |
| UAT-29 | Đặt song song nhiều sân cùng khách; gửi lại tạo lịch cố định | Không vượt giới hạn, không sinh lịch trùng |
| UAT-30 | Webhook lặp, hoàn tiền thừa chưa hạch toán | Một khoản thu; không trừ doanh thu sai |
