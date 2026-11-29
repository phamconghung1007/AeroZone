# AeroZone — Decision Register v2.1

Ngày 29/11/2026. Trạng thái **PROPOSED**, chưa có xác nhận riêng của chủ dự án. Việc yêu cầu hoàn thiện tài liệu không đồng nghĩa với duyệt mọi thay đổi nghiệp vụ. Khi chủ dự án duyệt, đổi từng mục thành APPROVED, ghi ngày/người duyệt; không tự đánh dấu. SRS v2.0 là baseline nguồn; các sửa đổi v2.1 được áp dụng khi duyệt. Không triển khai rule chưa duyệt.

| ID | Đề xuất | Trạng thái |
|---|---|---|
| D-01 | FakeBankTransferProvider trước; SePay adapter đầu tiên nếu xác minh hỗ trợ ngân hàng, test và phí; không cần credentials để dựng nền | PROPOSED |
| D-02 | Tài khoản nhận riêng từng chi nhánh, không trùng số account trong v1 | PROPOSED |
| D-03 | Manager/Admin xử lý tiền thừa/muộn thủ công trong ngày làm việc kế tiếp, có tham chiếu thực trả | PROPOSED |
| D-04 | Doanh thu = thực thu trừ thực hoàn theo PaymentTime; khoản chưa hạch toán đối soát riêng | PROPOSED |
| D-05 | Đổi lịch cùng chi nhánh/thời lượng, trước >=24h; định giá lại, cập nhật deadline, tạo yêu cầu hoàn nếu thu vượt giá mới | PROPOSED |
| D-06 | Không tự hạ hạng; trừ điểm theo chênh lệch điểm ròng | PROPOSED |
| D-07 | Hạn cọc chỉ áp dụng Online; cọc thiếu quá hạn cũng giải phóng sân và hoàn khoản đã thu | PROPOSED |
| D-08 | 11 settings (10 gốc + MinOnlineLeadMinutes); min duration cố định 60, max bội 30 | PROPOSED |
| D-09 | Ngoại lệ hoàn cọc Manager/Admin, bắt buộc lý do và audit | PROPOSED |
| D-10 | Seed 3 x 6 sân, 11 tài khoản + khách lẻ; không tự nhận có 213 legacy tests | PROPOSED |
| D-11 | Greenfield, namespace AeroZone; nếu repo có legacy code, kiểm kê trước khi thay | PROPOSED |
| D-12 | .NET 8 vì PRN212, bản vá cuối cho demo cô lập; production bị chặn đến khi nâng runtime còn hỗ trợ (.NET 10 LTS là ứng viên) | PROPOSED |
| D-13 | RefundRequests riêng, Payment Refund chỉ sau thực trả; hủy dưới 24h giữ tối đa cọc; hoàn phần trả trước dư | PROPOSED |
| D-14 | Deposit min(Final, round-up); zero deposit tự Confirmed; hoàn tất đơn đủ tiền không Payment 0; Final round AwayFromZero | PROPOSED |
| D-15 | Online lead 30p; deadline min(now+setting, start); grace cap start, chỉ giao dịch trước deadline đủ điều kiện | PROPOSED |
| D-16 | Gap Rule chỉ chặn tạo/đổi lịch; check-in không quá NoShow threshold; Customer đặt mọi chi nhánh hoạt động, chỉ chính mình | PROPOSED |
| D-17 | 17 bảng schema, snapshot giá, unique idempotency, khóa customer/court/booking/bank theo thứ tự; PayRef AZ+8 ký tự | PROPOSED |
| D-18 | 30 ngày mục tiêu RC; test theo coverage, 22 UAT gốc + 8 bổ sung; CSV Must, Excel Could | PROPOSED |
| D-19 | Khách lẻ không tích điểm; seed opening balance; giá seed minh họa phải phủ kín và được duyệt trước test nghiệp vụ | PROPOSED |

## Cách duyệt
- Day 01: chủ dự án có thể duyệt toàn bộ đề xuất hoặc nêu ngoại lệ; cập nhật bảng, SRS/SDS/schema cùng PR.
- Ưu tiên D-05,07,08,12–17 trước migration; D-01 xác minh trước tích hợp provider thật. Không chặn tạo repo hoặc skeleton không phụ thuộc nghiệp vụ.
- Nếu thay đổi mới: thêm ID, lý do, lựa chọn, ảnh hưởng FR/BR/UC, migration/test, người duyệt.
- Nguồn kiểm tra vòng đời .NET: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core (kiểm tra 29/11/2026). Không khẳng định SePay đã có sandbox hoặc tài khoản được kết nối.
