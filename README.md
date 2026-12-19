# AeroZone

Ứng dụng ASP.NET Core MVC quản lý sân cầu lông. Baseline v2.3 dùng SDK .NET 8.0.424 và EF Core 8.0.30 cho PRN212/demo cô lập.

## SQL Server phát triển

Trên Windows, mở Docker Desktop với Linux containers và dùng PowerShell 7. Từ thư mục gốc của clean clone, chạy:

```powershell
dotnet tool restore
dotnet restore AeroZone.sln --locked-mode
dotnet build AeroZone.sln --configuration Release --no-restore --warnaserror
./scripts/db-start.ps1
```

Với database local mới, review SQL migration rồi chạy `ApplyMigration` và `Seed` theo mục dưới. Nếu đã có database và volume của AeroZone, giữ `.env` cũ và dùng `Verify` cùng `VerifyPermissions` để kiểm tra.

`db-start.ps1` kiểm tra Docker context local, quyền sở hữu tài nguyên và cổng trước khi chạy. Lần đầu, script tạo hai mật khẩu ngẫu nhiên trong `.env` đã được Git bỏ qua. `.env.example` chỉ mô tả tên biến. Giữ `.env` cùng môi trường local để mở lại dữ liệu đang có.

Container `aerozone-sql` chạy SQL Server 2022 Developer từ `mcr.microsoft.com/mssql/server:2022-latest`, chỉ publish `127.0.0.1:14330`. Dữ liệu nằm trong Docker volume `aerozone-sql-data` tại `/var/opt/mssql`. Script in trạng thái health và digest thực tế. Floating tag phục vụ development. Testcontainers và CI dùng digest bên dưới.

AZ-004 đã kiểm chứng SQL Server `16.0.4325.4` trên `linux/amd64` với image `mcr.microsoft.com/mssql/server@sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f`.

Trong AZ-018, GitHub Actions nhận `404 MANIFEST_UNKNOWN` khi tải manifest CU28 đã pin, trước khi chạy các assertion SQL. MCR vẫn liệt kê manifest trong catalog tại thời điểm điều tra. Chủ dự án phê duyệt thay riêng image cho Testcontainers và CI bằng `mcr.microsoft.com/mssql/server:2022-CU27-GDR2-ubuntu-22.04`, pin theo `mcr.microsoft.com/mssql/server@sha256:11927f5edc5122658e90b3a80ee36e8aef779310bf771415c1d89271859c73fd`. CI tải từ pin trong fixture và kiểm Ubuntu 22.04, `linux/amd64`. Fixture kiểm SQL Server 2022 Developer `16.0.4315.2` và ghi phiên bản thực tế trong TRX. [CI gặp lỗi](https://github.com/phamconghung1007/AeroZone/actions/runs/47498625711/job/145607337295)

SQL development hiện có vẫn là CU28 `16.0.4325.4`. `2022-latest` hiện có thể tải build khác khi tạo mới. Giữ container, image CU28 trong cache, volume và `.env` đang dùng. Nếu cần phục hồi container, xác minh lại nguồn image và build CU28 trước khi dùng với volume development.

```powershell
docker ps --filter name=aerozone-sql
docker volume inspect aerozone-sql-data --format '{{.Name}} {{.Driver}}'
```

## Nhận sân nhanh và lịch cố định (AZ-019)

- Trong **Lịch sân**, chọn **Nhận sân nhanh**, thời lượng, sân và khách. Ví dụ 17:18 dùng khung bắt đầu 17:00. Máy chủ kiểm cả phần đã trôi qua của khung và hai đơn kề bên. Nếu chờ khóa làm đổi khung, hệ thống yêu cầu xem lại trước khi ghi. Có thể chọn hồ sơ thường, tra chính xác số điện thoại hoặc dùng hồ sơ **Khách lẻ** dùng chung. Điện thoại liên hệ là tùy chọn. Đơn vào thẳng `CheckedIn`, cọc 0, và giữ tỷ lệ cọc snapshot. Khách thường được áp dụng chiết khấu hạng và có thể nhận điểm khi hoàn tất trên panel hiện có. Khách lẻ dùng chung không có chiết khấu hoặc điểm.
- Trong **Lịch cố định**, chọn sân, khách, thứ, giờ và ngày chơi đầu tiên. Xem trước bốn ngày cách nhau bảy ngày. **Sinh lịch** ghi một lịch và các tuần hợp lệ trong cùng transaction. Kết quả hiển thị tuần bị bỏ và lý do đã lưu. Nếu cả bốn không hợp lệ, không ghi lịch hay tăng sequence. Quy tắc chủ dự án phê duyệt yêu cầu cùng sân, thứ, giờ bắt đầu và kết thúc, khoảng ngày giao nhau, lịch đang active và chưa qua ngày kết thúc theo giờ Việt Nam thì mới từ chối trùng chuỗi. Khung giờ giao một phần và các đơn hiện có thuộc lịch inactive hoặc hết hạn vẫn được kiểm theo từng booking thực tế.
- Để hủy lịch, mở chi tiết và xem trước từng booking, tiền đã trả, khoản hoàn đang mở, tiền giữ theo chính sách và nghĩa vụ hoàn mới. Xác nhận lại nếu trạng thái, version hoặc kết quả tài chính thay đổi. Chỉ hủy đơn Pending/Confirmed còn trước Start. Lịch active có thể hủy với 0 đơn đủ điều kiện. Hủy lịch, các nghĩa vụ hoàn, audit và receipt ghi nguyên tử. Yêu cầu hoàn đi qua duyệt và thực trả do Manager/Admin xử lý.
- Nếu mất phản hồi, **Kiểm tra biên nhận** tra đúng yêu cầu trong phạm vi quyền hiện tại. Cùng key trả kết quả đã ghi. Trình duyệt chỉ lưu key trong session storage của tab. Payload dùng để thử lại còn trong bộ nhớ của trang hiện tại. Sau reload có thể tra receipt, còn tab đã đóng hoặc tab khác có thể không có key để phục hồi.
- Hai quyền runtime mới là `INSERT FixedSchedules` và `UPDATE FixedSchedules.IsActive`. Chạy `GrantAuthentication` rồi `VerifyPermissions` cho môi trường development đã có. Dùng `Verify` để kiểm liên kết lịch/đơn, bốn ngày, trạng thái WalkIn, block giá và receipt. Gia hạn, worker và realtime thuộc phạm vi sau.

Final review bổ sung SQL tests quan sát `APPLICATION WAIT` trước khi nhả khóa. Hủy cả lịch được kiểm với thu cọc, check-in và hủy từng đơn ở cả hai thứ tự commit. Kiểm riêng tranh khóa Court giữa sinh lịch và Counter Create, rollback ở biên ghi dữ liệu/receipt và phục hồi kết quả khi mất xác nhận commit. Với mẻ 4 tuần tạo 3 đơn, test ghi nhận 44 lệnh SQL trong 160,17 ms ở lượt tập trung và 220,51 ms trong Full. Browser giữ key còn chờ đối soát nếu lần gửi lại nhận `BKG_CONCURRENCY`.

Final review local đạt 338 Offline và 487 Full, gồm 149 ca SQL Server Developer `16.0.4315.2`, với 0 fail, 0 skip và Application coverage 96,07% (734/764). Ba bộ TRX giữ đủ 461 tên AZ-018 và 477 tên AZ-019 trước final review. Node đạt 69 ca. Trong Full cuối, Preview p95 123,45 ms với 8 lệnh SQL, Schedule 69,97 ms với 5 lệnh và Create có dữ liệu 143,40 ms.

Lượt triển khai local ban đầu đo Schedule p95 138,25 ms với 5 lệnh SQL. Preview với 8 lệnh là 167,87 ms trong Full và 107,50 ms khi đo riêng. Create là 330,81 ms với lịch có dữ liệu, 1.027,03 ms với lịch trống ở lượt đầu và 300,96 ms ở lượt đo lại. Hai lần đầu vượt ngưỡng tương ứng. Ba lượt đối chiếu ghép dùng SHA AZ-018 `4e8600025fd9153f80233f6ec4674e398ec23513`, cùng dữ liệu, warmup, số mẫu và tải chào 50 yêu cầu/giây.

| Lượt | Preview AZ-018 p95 (ms) | Preview AZ-019 p95 (ms) | Create lịch trống AZ-018 p95 (ms) | Create lịch trống AZ-019 p95 (ms) |
|---|---:|---:|---:|---:|
| 1 | 77,15 | 94,21 | 169,00 | 162,82 |
| 2 | 91,01 | 70,16 | 177,46 | 157,88 |
| 3 | 113,28 | 48,11 | 159,07 | 178,27 |

Mỗi lần Create ghi 200/200 booking mới, không retry hay overlap. Mọi lần Preview đều dùng 8 lệnh SQL. Chênh lệch đổi chiều theo lượt và chưa cho thấy suy giảm có hệ thống trong so sánh ghép. Chưa xác định được nguyên nhân của hai số đo ban đầu. CI có bước đo riêng lịch trống để đối chiếu với ngưỡng, còn hiệu năng production chưa được đo.

Final review đối chiếu SQL development với `StartedAt=2026-12-05T12:41:58.202622313Z`. Lần nghiệm thu trước quan sát `2026-12-05T02:07:36.285579898Z`. Chưa xác định nguyên nhân chênh lệch trước final review. Đối chiếu đầu kỳ xác nhận cùng container, image, volume, InitialCreate, dữ liệu và quyền runtime sau hai grant AZ-019 đã phê duyệt.

Chrome qua Kestrel HTTPS cô lập ở 1280, 820 và 390 px. Đã kiểm nhận sân khách lẻ và quyết toán, sinh lịch ba tuần và bỏ một tuần, giữ key khi mất phản hồi rồi gặp tranh khóa, tra receipt sau reload, bốn tuần xung đột, xác nhận hủy lỗi thời và ngừng lịch khi còn 0 đơn đủ điều kiện. Ca hủy riêng tạo đúng một nghĩa vụ hoàn và vẫn truy cập được danh sách hoàn. Không có cuộn ngang trong hộp thoại nhận sân tại 390 px hoặc trang hủy tại 820 px. Preview chậm nhất trong lượt final review là 342,20 ms, gồm debounce.

## Tác vụ nền, lịch realtime và nhật ký hoạt động (AZ-020)

- `Workers:Enabled` mặc định tắt. Compose development giữ `Workers__Enabled=false` để bảo toàn dữ liệu lâu dài. Bật `Workers__Enabled=true` khi chạy Kestrel với SQL fixture cô lập. Worker quét ngay khi khởi động và dùng `PeriodicTimer` 60 giây. Mỗi lượt xử lý tối đa bốn batch, mỗi batch tối đa 64 ID theo thứ tự. Mỗi booking có transaction riêng. Cursor tiếp tục ở lượt sau nếu chạm giới hạn, và một ứng viên lỗi không chặn các ID tiếp theo. Mô hình vận hành hiện tại dùng một instance Web. Hai lời gọi trùng vẫn an toàn qua khóa SQL và trạng thái đã commit.
- Online Pending hết hạn tại `H` đã lưu. Counter/System Pending hết hạn tại Start, kể cả từng đơn Fixed. `Confirmed` chuyển `NoShow` sau `Start + grace` hoặc tại `End`. Quá hạn cọc hoàn toàn bộ tiền đang có sau khi trừ khoản đang chờ hoàn. NoShow giữ tối đa cọc và hoàn phần dư sau khi trừ khoản đang chờ hoàn. Worker ghi audit `System`, lý do và trạng thái cùng nghĩa vụ hoàn. Thành công được nhận diện bằng trạng thái đã commit, và audit tương quan hỗ trợ khi mất xác nhận commit. Nhân viên tiếp tục duyệt và ghi thực trả theo luồng hiện có.
- Hub `/hubs/schedule` chỉ dành cho Operations và kiểm lại quyền SQL mỗi lần đăng ký chi nhánh. Tín hiệu `bookingChanged` chứa chi nhánh và ngày chơi, ngày `null` dùng cho thay đổi ảnh hưởng toàn chi nhánh. Grid đọc lại API, gộp tín hiệu trong 150 ms và giữ form đang mở. Khi mất realtime, banner tiếng Việt hiện cùng polling 15 giây. Khi kết nối lại, trình duyệt đăng ký chi nhánh hiện tại và tải lại. Khi tab hiện lại, grid đọc lại API kể cả nếu SignalR vẫn kết nối. Phát tín hiệu sau commit theo best effort, không có outbox bền vững. Phiên bị thu hồi có thể còn nhận tín hiệu vô danh cho tới khi rời nhóm hoặc bị ngắt, API tiếp theo kiểm lại quyền.
- Admin xem `/manage/audit-logs`, lọc ngày Việt Nam, actor, vai trò, chi nhánh, hành động, kết quả, correlation và entity ID. Mỗi trang tối đa 20 bản ghi, xếp theo thời điểm và ID giảm dần. Chi tiết hiển thị metadata và các trường trạng thái được phép từ JSON lịch sử. Nhật ký và receipt tiếp tục được giữ theo R5.
- OTP là lệnh vận hành riêng. DBA chủ động cấp login SQL `aerozone_otp_maintenance`, chạy `scripts/otp-maintenance-permissions.sql` và `scripts/verify-otp-maintenance-permissions.sql` trên đúng database. Cung cấp `ConnectionStrings__OtpMaintenance` qua môi trường của tác vụ và chạy `dotnet AeroZone.Web.dll --otp-maintenance`. Lập lịch ở mức vận hành theo backlog, một lượt tối đa 64 lượt đóng và 64 lượt xóa. Tác vụ giữ lease 20 giây và toàn bộ mốc retention 24 giờ, chạy cùng khóa đích/flow với OTP. Login thường không có quyền xóa challenge. Startup Web không dùng credentials bảo trì. Bank inbox, webhook và xác minh ngân hàng tự động tiếp tục thuộc AZ-024.

### Runtime và SignalR client

Windows x64 dùng `. ./scripts/use-aspnet-runtime.ps1` trong shell hiện tại trước khi chạy ứng dụng hoặc test. Script xác minh SHA-512 của archive Microsoft và giữ runtime riêng dưới `artifacts/dotnet-8.0.34`. SDK vẫn là `8.0.424`. Cổng `dotnet AeroZone.Web.dll --verify-aspnet-runtime` in CLR và assembly SignalR từ shared framework thực nạp. Web chặn startup khi thiếu cặp `8.0.34`. Docker dùng image MCR `aspnet:8.0.34-bookworm-slim` có manifest SHA-256 `dccacae9e0e103b5d3ba5fbe442dd8d3316b990cd8f2ec9be0a0ec9db0c0e520`, amd64 `f34fd5466d42d8f21b41f9f752622838c1de794c95de167eb371ba22d3fadb5a`. CI kiểm checksum archive Linux, assembly thực nạp trong Web/MVC và runtime trong image đã build. Package lock không có bản SignalR hoặc Http.Connections app-local thuộc advisory. [Bản phát hành Microsoft](https://github.com/dotnet/core/blob/main/release-notes/8.0/8.0.34/8.0.34.md) · [CVE-2026-114146](https://github.com/dotnet/aspnetcore/security/advisories/GHSA-67wp-ghc2-fw2g)

Browser dùng bundle MIT tự host từ npm `@microsoft/signalr@8.0.29`. SRI archive là `sha512-yzszFiTAuRxHm3qxNaSan3YzN8dffLqQcc3ZNJD2tn9eInCBBi7u2xCJ6AVNXjw19RDoBc+NPWfYN43K1HcjdA==`. SHA-256 của `dist/browser/signalr.min.js` là `b052d8d2d37dce0e911792322f3b2472b736a6658c0870a44ec2a4274fa189f7`. CI kiểm hash file. Truy vấn OSV ngày 2026-12-06 theo đúng package npm/version trả về 0 advisory. Bundle browser tự chứa, kèm MIT và third-party notices. [Registry npm](https://www.npmjs.com/package/@microsoft/signalr/v/8.0.29) · [OSV API](https://google.github.io/osv.dev/api/)

Chrome qua Kestrel HTTPS với hai phiên đăng nhập độc lập đã đo từ phản hồi HTTP sau commit đến khi grid phiên kia cập nhật. Tạo đơn mất 256 ms, thu cọc 322 ms, check-in 288 ms và hủy 333 ms. Khi ngắt transport, polling đầu tiên chạy sau 15.005 ms và grid phục hồi qua SignalR sau 27.214 ms. Trong lượt đo timer 60 giây, API thấy sân được giải phóng sau 30.722 ms kể từ hạn, với cận trên từ commit đến grid lần lượt 341 ms cho quá hạn cọc và 342 ms cho NoShow. Các lượt kiểm chạy trên SQL fixture cô lập và Chrome xác thực đầy đủ chứng chỉ HTTPS.

Lượt Full đầu ghi nhận Preview p95 194,38 ms với 8 lệnh SQL, vượt ngưỡng 150 ms. Schedule p95 là 96,05 ms với 5 lệnh, Create p95 là 380,85 ms khi lịch có dữ liệu và 500,95 ms khi lịch trống. Cả hai lượt Create nhận và lưu 200/200 ở tải chào 50 yêu cầu/giây, không có retry hoặc overlap. Lượt Chrome chức năng chạy trong thời gian Full ghi nhận báo giá chậm nhất 603,70 ms, gồm debounce, vượt ngưỡng 500 ms.

Lượt đo ghép tuần tự trên cùng máy và cùng runtime ghi nhận Chrome báo giá tối đa 454,10 ms ở AZ-019 và 426,20 ms ở AZ-020. Lượt ghép Preview trên cùng pinned SQL fixture ghi nhận p95 170,88 ms ở AZ-019 và 212,62 ms ở AZ-020. Cả hai vượt ngưỡng 150 ms và dùng 8 lệnh SQL. Tổng thời gian thực thi đo ở driver có p95 lần lượt 55,74 và 55,78 ms. Cặp số đo này chưa xác định được nguyên nhân của độ trễ end-to-end.

Final review ngày 2026-12-06 thực hiện thêm ba cặp bằng runtime 8.0.34. AZ-019 trong bảng là đối chứng chẩn đoán trên runtime đã vá. Mỗi phép đo dùng cùng 155 booking, 5 warmup, 35 request tuần tự, 8 lệnh SQL và worker tắt.

| Lượt | AZ-019 HTTP p50/p95/max (ms) | AZ-020 HTTP p50/p95/max (ms) | SQL driver p95 AZ-019 / AZ-020 (ms) |
|---|---:|---:|---:|
| 1 | 71,29 / 91,73 / 318,31 | 69,12 / 123,21 / 183,15 | 24,21 / 33,19 |
| 2, đo AZ-020 trước | 72,49 / 157,87 / 161,18 | 71,50 / 166,32 / 351,65 | 49,16 / 41,60 |
| 3 | 66,38 / 103,49 / 147,70 | 106,12 / 204,96 / 222,25 | 20,27 / 57,71 |

Log MVC tách p95 của action lần lượt 60,92 / 96,34 ms, 100,51 / 109,37 ms và 52,84 / 137,31 ms theo cặp AZ-019 / AZ-020. Lệnh lấy khóa cấu hình, gồm cả thời gian đợi nếu có, có p95 từ 5 đến 8 ms. Các phần mở kết nối, đợi xử lý và serialization chưa được đo riêng. Hai phân phối action và end-to-end đều cho thấy độ trễ ở phần đuôi nhưng chưa tách được độ trễ theo từng công đoạn của cùng request. Source Preview giữ truy vấn, khóa và kiểm quyền hiện hành. Cả ba cặp cho p95 AZ-020 cao hơn đối chứng, và hai lượt AZ-020 vượt 150 ms. Chưa xác định được điểm sửa có bằng chứng đủ để đổi query, middleware hoặc cấu hình bảo mật.

Trước final review, locked restore và Release `--warnaserror` đạt 0 warning, 0 error. Offline có 340 ca, Full có 510 ca gồm 170 ca SQL Server, tất cả qua với 0 fail và 0 skip. So sánh TRX giữ đủ 487 tên ca AZ-019. Coverage dòng Application đạt 96,16% (752/782). Node 24.22.3 qua 71 ca, giữ đủ 69 ca nền. Audit list dùng 4 lệnh SQL và detail dùng 3, gồm xác thực phiên và phân quyền. Preview p95 trên ngưỡng ở 153,87 ms với 8 lệnh. Schedule p95 75,31 ms với 5 lệnh. Create p95 442,03 ms với lịch có dữ liệu và 442,14 ms với lịch trống, mỗi lượt lưu 200/200 ở tải chào 50 yêu cầu/giây. Hai lượt tranh cùng ô nhận đủ 50 và 1.000 yêu cầu, mỗi lượt lưu đúng một booking và không có overlap. Batch Fixed tạo 3/4 booking trong 517,03 ms với 44 lệnh SQL.

Sau các sửa lỗi final review, Full có 511 ca gồm 171 ca SQL Server và giữ đủ toàn bộ 510 ca của lượt trước. Offline vẫn 340 ca, Node 71 ca, coverage Application 96,16% (752/782), 0 fail và 0 skip. Preview p95 139,66 ms, Schedule 95,19 ms, Create lịch có dữ liệu 358,21 ms, Create lịch trống 214,57 ms. Cả hai Create vẫn lưu 200/200, và các ca tranh cùng ô 50/1.000 yêu cầu vẫn lưu mỗi ca đúng một booking với 0 overlap. Fixed tạo 3/4 booking trong 263,07 ms với 44 lệnh. Fixture backlog xử lý 70 booking theo thứ tự ID trong 6,87 giây ở Full và 11,58 giây ở lượt tập trung, đồng thời bỏ qua một bản ghi lỗi. Thời gian backlog là phép đo trên fixture cô lập kể từ khi khởi động, với đồng hồ nghiệp vụ cố định.

Chrome cuối ghi nhận báo giá tối đa 352,10 ms, cập nhật từ phản hồi sau commit đến grid phiên kia trong 226–294 ms, polling đầu tiên sau 15,02 giây và reconnect kèm tải lại sau 27,08 giây. Với timer thật, API quan sát sân trống sau 30,39 giây kể từ hạn cọc, cận trên từ commit đến grid là 570 ms cho cả expiry và NoShow. Preview đạt ngưỡng trong Full cuối. Chênh lệch p95 trong các cặp chẩn đoán vẫn cần làm rõ trước nghiệm thu. Hiệu năng production chưa được đo.

Ngày 2026-12-06, chủ dự án cho phép commit implementation và chạy CI tham chiếu với chênh lệch Preview tương đối còn chưa rõ nguyên nhân. Ngưỡng tuyệt đối 150 ms và cách đo giữ nguyên. Chênh lệch này được theo dõi tại AZ-028, kể cả khi các ngưỡng tuyệt đối trên CI đạt. Phạm vi chấp thuận vẫn là PRN212/demo cô lập.

## Migration, seed và verify

Migration nằm tại `src/AeroZone.Infrastructure/Persistence/Migrations/`. Seeder nằm tại `src/AeroZone.Infrastructure/Persistence/Seeding/DatabaseSeeder.cs`. Sinh SQL review vào thư mục `artifacts/` đã được Git bỏ qua.

```powershell
$efProjects = @('--project', 'src/AeroZone.Infrastructure', '--startup-project', 'src/AeroZone.Web')
dotnet ef migrations script 0 InitialCreate @efProjects --configuration Release --no-build --output artifacts/az004/InitialCreate.sql
dotnet ef migrations script --idempotent @efProjects --configuration Release --no-build --output artifacts/az004/InitialCreate.idempotent.sql
# Sau khi review hai script:
./scripts/db-verify.ps1 -Action ApplyMigration
./scripts/db-verify.ps1 -Action Counts
./scripts/db-verify.ps1 -Action Seed
./scripts/db-verify.ps1 -Action Counts
./scripts/db-verify.ps1 -Action Seed
./scripts/db-verify.ps1 -Action Counts
./scripts/db-verify.ps1 -Action VerifyFixtures
./scripts/db-verify.ps1 -Action VerifyPermissions
./scripts/db-verify.ps1 -Action ListMigrations
```

`ApplyMigration` dùng `sa` cho bootstrap local, kiểm danh tính engine và lịch sử database trước khi apply. Runtime đọc `ConnectionStrings:Default`. CLI đọc `ConnectionStrings:Maintenance`, chạy rồi thoát. Script cấu hình các biến môi trường theo từng thao tác rồi khôi phục giá trị cũ. `Seed` gọi `--seed-only` trong Development với `AeroZone__Database__AllowDemoSeed=true`. Ứng dụng Web không tự migrate khi khởi động.

Với database development đã có, chạy `./scripts/db-verify.ps1 -Action GrantAuthentication` để áp dụng quyền runtime của checkout hiện tại. Lệnh có thể chạy lại và tự kiểm bằng runtime login. Quyền xác thực của AZ-007 gồm thêm hàng vào `Users`, `Customers`, `ExternalLogins`, `VerificationChallenges` và `AuditLogs`, cùng cập nhật cột credential/lockout/stamp, liên hệ đã xác minh, `ExternalLogins.LastLoginAt` và vòng đời OTP. UC-39 xóa hàng liên kết tương ứng trong `ExternalLogins` sau khi kiểm hai bằng chứng. Phần AZ-008 bên dưới mô tả quyền quản trị bổ sung. Migration history, Data Protection keys và các bảng giao dịch giữ quyền đọc. Dọn OTP theo retention cần quyền bảo trì riêng.

`Verify` gọi `--verify` chỉ đọc, kiểm schema và toàn vẹn chung. `VerifyFixtures` gọi `--verify --fixtures` để kiểm số lượng và giá trị mẫu trên database vừa seed. Chạy `Verify` nếu dữ liệu đã được sử dụng hoặc chỉnh sửa. Hai lệnh kiểm tra trả mã khác 0 khi phát hiện lỗi.

Muốn khởi động Web với tài khoản runtime, có thể nạp biến chỉ trong phiên PowerShell hiện tại:

```powershell
. ./scripts/db-common.ps1
$secrets = Read-DbSecrets
$env:ConnectionStrings__Default = New-DbConnectionString AeroZoneDb aerozone_app $secrets.AEROZONE_APP_DB_PASSWORD
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/AeroZone.Web --no-launch-profile -- --urls https://localhost:18443
```

## Kết nối từ SSMS hoặc VS Code

Chọn SQL Server Authentication, server **`127.0.0.1,14330`** (tương đương `localhost,14330` khi client dùng IPv4), database **`AeroZoneDb`**, user **`aerozone_app`**. Lấy mật khẩu runtime từ `AEROZONE_APP_DB_PASSWORD` trong `.env`. Bật mã hóa và chỉ bật **Trust Server Certificate** cho container development này. Instance Windows `MSSQLSERVER` là một đích riêng.

## Kiểm thử và CI

```powershell
./scripts/test.ps1 -Mode Offline  # unit và integration offline
./scripts/test.ps1 -Mode Full     # offline và toàn bộ test SQL Server thật
./scripts/test.ps1 -Mode Sql      # chỉ test SQL Server thật
./scripts/nuget-audit.ps1
```

Chạy locked restore và Release build trước khi dùng script. Full và Sql yêu cầu Docker Linux amd64 qua Docker Desktop trên Windows hoặc socket local `/var/run/docker.sock` trên Linux, có quyền kéo image và truy cập Docker engine. Testcontainers tự cấp mật khẩu, cổng loopback động và database `AeroZoneDb_Test_<unique>` cho mỗi ca. Test kết thúc thì fixture xóa container tạm cùng các database trong container. Cần Docker kể cả khi gọi `dotnet test` trực tiếp. Runner Full báo lỗi khi Docker thiếu, có test lỗi hoặc skip, hoặc kết quả TRX thiếu một trong 5 ca SQL bắt buộc. Kết quả TRX nằm trong `artifacts/test-results/`.

Workflow [CI](.github/workflows/ci.yml) dùng Ubuntu 24.04, SDK theo `global.json`, locked restore, Release build, test Full, cổng line coverage Application tối thiểu 85%, EF pending model check, NuGet advisory feed, Docker build và kiểm tra Web từ chối fake khi khởi động ở Production. Kết quả local AZ-005 là 100% trên 31/31 dòng thực thi hiện có của tầng Application.

## Web và SQL qua Docker Compose

Từ clean clone, cài Docker Desktop có Compose hỗ trợ `include`. Chạy `db-start.ps1` và chuẩn bị database theo các bước trên. Sau đó:

```powershell
./scripts/https-setup.ps1
./scripts/db-verify.ps1 -Action GrantAuthentication
./scripts/web-start.ps1
```

`https-setup.ps1` trust chứng chỉ development localhost trong tài khoản Windows hiện tại. Nếu Windows hiện hộp thoại, kiểm tra tên chứng chỉ và xác nhận. PFX và mật khẩu lưu ngoài Git trong `%LOCALAPPDATA%/AeroZone/DevelopmentTls`. Compose mount riêng PFX read-only. `web-start.ps1` kiểm tra cổng, validate Compose ở chế độ quiet và chỉ khởi động Web. Web dùng mạng Docker và runtime account `aerozone_app` để kết nối `sql,1433`.

Mở [trang đăng nhập](https://localhost:18443/account/login). HTTPS bind loopback cổng 18443. HTTP cổng 18080 dành cho trang chủ và health probes. GET vào đường dẫn xác thực chuyển sang HTTPS và HTTP POST xác thực bị từ chối. Có thể chọn cổng trống bằng `-Port` hoặc `-HttpsPort`. .NET 8 chỉ dùng cho PRN212/demo cô lập.

`web-start.ps1` xác minh PFX đã được trust trong tài khoản Windows hiện tại. Sau khi Web lên, script xác thực TLS cho `localhost` và đối chiếu thumbprint Kestrel với PFX trước khi báo ready. Nếu trình duyệt báo lỗi chứng chỉ, chạy `dotnet dev-certs https --check --trust` dưới tài khoản đang mở trình duyệt và kiểm tra URL bằng `curl.exe -q --fail https://localhost:18443/health/ready`. Nếu cần thiết lập lại, chạy `https-setup.ps1` rồi `web-start.ps1` từ cùng tài khoản Windows.

Trong final review AZ-006, chủ dự án xác nhận trang đăng nhập mở được trong Codex Web Preview, Microsoft Edge và Google Chrome. Nguyên nhân chính xác của lỗi chứng chỉ từng xảy ra trong Preview chưa được xác định.

- `/health/live` trả 200 khi tiến trình Web hoạt động.
- `/health/ready` trả 200 khi truy vấn SQL thành công bằng runtime account, hoặc 503 nếu không sẵn sàng.
- Nếu Web chưa healthy, kiểm tra SQL bằng `./scripts/db-verify.ps1 -Action VerifyPermissions` và trạng thái bằng `docker ps --filter name=aerozone`.

Dừng riêng Web bằng `docker stop aerozone-web-1`. Dùng `./scripts/db-stop.ps1` nếu cần dừng SQL. Cả hai thao tác giữ volume và dữ liệu.

## Đăng nhập và Google OIDC

Trong development cô lập, dùng các fixture `admin`, `manager1`, `staff1_1`, `customer1` với mật khẩu demo `123456`. Customer 1 cũng có thể dùng `customer1@example.invalid`, `0900000001` hoặc `+84900000001`. Operations chuyển tới `/ops/schedule`, khách hàng tới `/portal/search`. Hai nơi này là trang tạm có kiểm quyền. Đăng xuất dùng nút gửi POST có CSRF. Phiên bắt buộc đổi mật khẩu chỉ được đổi mật khẩu hoặc đăng xuất trước khi truy cập các trang nghiệp vụ.

Sau khi có phê duyệt thử Google thật, trong Google Auth Platform cấu hình màn hình đồng ý, thêm tài khoản thử nghiệm và tạo OAuth client **Web application**. Thêm chính xác `https://localhost:18443/signin-google` vào Authorized redirect URIs. Đặt `Authentication:Google:Enabled=true` và lưu `Authentication:Google:ClientId`, `Authentication:Google:ClientSecret` vào User Secrets của Web khi chạy trực tiếp. Với Compose, dùng `Authentication__Google__Enabled`, `Authentication__Google__ClientId`, `Authentication__Google__ClientSecret` trong môi trường local. Nếu đổi cổng, cập nhật callback và `Authentication:PublicOrigin` khi chạy Web trực tiếp. Bật claim `auth_time` cho client để thử liên kết, gỡ liên kết và thiết lập mật khẩu cho Google-only. Các thao tác này yêu cầu thời điểm xác thực Google mới và từ chối xác nhận từ phiên Google cũ. Form đăng nhập nhận subject đã liên kết. Khách mới bắt đầu bằng nút Google trên trang đăng ký. [Hướng dẫn Google OpenID Connect](https://developers.google.com/identity/openid-connect/openid-connect)

### Đăng ký, đặt lại mật khẩu và phương thức đăng nhập (AZ-007)

| Trang | Đường dẫn HTTPS local |
|---|---|
| Đăng ký email, số điện thoại hoặc Google | [Đăng ký](https://localhost:18443/account/register) |
| Đặt lại mật khẩu Customer | [Quên mật khẩu](https://localhost:18443/account/recovery) |
| Đổi mật khẩu và hoàn tất phiên bắt buộc | [Đổi mật khẩu](https://localhost:18443/account/password) |
| Liên kết/gỡ Google hoặc thiết lập mật khẩu | [Phương thức đăng nhập](https://localhost:18443/account/methods) |

OTP có sáu chữ số, hiệu lực 15 phút từ lúc provider chấp nhận, gửi lại tối thiểu sau 30 giây. Server giới hạn năm suất gửi mỗi giờ trên cùng đích/mục đích, tính cả lỗi gửi. Lần nhập sai thứ năm khóa mã. Mã đúng được dùng trong cùng giao dịch với thay đổi tài khoản. Một lần gửi lại thành công vô hiệu mã trước đó trong cùng luồng. Mật khẩu mới có ít nhất tám ký tự, chứa chữ và số và tối đa 72 byte BCrypt. Sau đổi hoặc đặt lại mật khẩu, đăng nhập lại bằng thông tin mới. Quyền Customer và các role vận hành vẫn dùng chính sách riêng.

Giới hạn bổ sung là 10 yêu cầu/phút theo IP kết nối và theo flow hoặc tài khoản cho các nhóm gửi và xác minh. POST hoàn tất đăng ký có ngân sách riêng 5 lần/giờ/IP theo NFR-SEC-07. SQL tạm khóa xác minh sau 10 lần sai cộng dồn từ các challenge đã giữ suất trong giờ gần nhất, theo đích/kênh/mục đích hoặc tài khoản/mục đích. Ngưỡng 10 cho phép hai lượt thử đủ năm lần nhưng chặn việc tiếp tục đoán bằng cách tạo flow mới. Với khôi phục, phản hồi khởi tạo dùng cùng nội dung và chờ tối thiểu 9 giây để che khác biệt giữa tra cứu không đủ điều kiện và provider có timeout 8 giây.

OTP mặc định tắt. Khi thử cục bộ, đặt `Otp:Enabled=true`, `Otp:ActiveKeyVersion=v1` và `Otp:HmacKeys:v1` trong User Secrets hoặc biến môi trường. Tạo key từ ít nhất 32 byte ngẫu nhiên bằng CSPRNG rồi mã hóa Base64. Với Compose, đặt `Otp__Enabled`, `Otp__ActiveKeyVersion`, `Otp__HmacKeys__v1` trong file local `.aerozone-otp.env` được Git và Docker build bỏ qua. Giữ khóa phiên bản cũ đến khi challenge tương ứng đã hết hạn. Khởi động lại riêng Web bằng `./scripts/web-start.ps1` với chứng chỉ HTTPS hiện có.

Development có thể bật `Messaging:Email:Mode=Fake` hoặc `Messaging:Sms:Mode=Fake` qua User Secrets hoặc tên biến như `Messaging__Email__Mode` trong file cấu hình local của Compose. Fake chạy trên Dev/test. Sink đọc mã chỉ tồn tại trong test, theo từng test case. Để chạy luồng đầy đủ, dùng `./scripts/test.ps1 -Mode Full` trên SQL Server Testcontainers cô lập. `./scripts/test.ps1 -Mode Offline` kiểm tra policy và MVC mà không cần Docker. Provider Google giả trong test xác minh OIDC và DB. Provider Google, Email và SMS thật chờ mốc kiểm chứng riêng.

DP key của Web Compose tiếp tục nằm trong volume riêng của development. Cookie tạm bảo vệ flow và proof bằng Data Protection. Production cần cấu hình kho khóa dùng chung và mã hóa khóa lưu trữ theo mốc được duyệt.

AZ-020 giao phần dọn OTP cho chủ dự án phụ trách vận hành CSDL. Theo DATABASE_DESIGN §2.19, job đóng reservation đã hết lease trước, rồi chỉ xóa challenge hết hạn hoặc đã kết thúc khi đã qua tối thiểu 24 giờ từ `CreatedAt` và mọi mốc `SentAt`, `ExpiresAt`, `ConsumedAt`, `InvalidatedAt` hiện có. Job dùng tài khoản bảo trì riêng với quyền đọc, cập nhật trạng thái cần thiết và xóa trên `VerificationChallenges`. Xác minh job giữ nguyên history dùng tính quota, cooldown và giới hạn xác minh trước khi bật. `aerozone_app` giữ nguyên quyền hiện tại.

Cookie dùng ASP.NET Core Data Protection. Compose giữ key ring development trong volume riêng `aerozone_web-keys`. UID Web sở hữu thư mục mode `0700` và file khóa mode `0600`. Final review xác nhận cùng cookie Customer còn hiệu lực sau khi restart riêng Web. Key ring này dành cho demo local, không mã hóa ở tầng ứng dụng. Lưu khóa trong SQL và mã hóa at rest sẽ được triển khai theo D-17a khi mốc tương ứng được duyệt.

## Cấu hình và bí mật

`ConnectionStrings:Default` dành cho Web runtime. `ConnectionStrings:Maintenance` dành cho CLI AZ-004 và giữ kiểm tra đích SQL development. Compose lấy mật khẩu runtime từ `.env` local. Khi chạy trực tiếp ở Development, dùng User Secrets của `src/AeroZone.Web` hoặc biến môi trường với `__` thay cho `:`.

| Setting | Cách dùng |
| --- | --- |
| `Messaging:Email:Mode`, `Messaging:Sms:Mode` | Mặc định `Disabled`. Đặt `Fake` trong Development/demo cô lập để nhận kết quả mô phỏng. |
| `Messaging:Email` | Chế độ `External` kiểm tra `Host`, `Username`, `Password`, `Sender` và từ chối khởi động khi chưa có adapter. |
| `Messaging:Sms` | Chế độ `External` kiểm tra `Endpoint`, `ApiKey`, `Sender` và từ chối khởi động khi chưa có adapter. |
| `Authentication:Google` | `Enabled=true` yêu cầu `ClientId` và `ClientSecret`. Đây là validation cấu hình cho milestone tích hợp OAuth. |
| `Otp` | `Enabled=true` yêu cầu `ActiveKeyVersion` và `HmacKeys:<version>`. Key được cấp riêng và có 32–128 byte trước khi mã hóa base64. |

Ví dụ bật fake cho Web chạy trực tiếp:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet user-secrets set 'Messaging:Email:Mode' 'Fake' --project src/AeroZone.Web
dotnet user-secrets set 'Messaging:Sms:Mode' 'Fake' --project src/AeroZone.Web
```

Fake chỉ chấp nhận khi có opt-in ở Development. Cấu hình không hợp lệ dừng startup với mã 2 và thông báo đã loại bỏ giá trị cấu hình. Test có thể truyền bộ thu riêng để kiểm tra nội dung và mô phỏng `Rejected` hoặc `Uncertain`. Web chạy bình thường không lưu nội dung fake, không có endpoint đọc và không ghi OTP hoặc đích nhận vào log.

### Quản trị chi nhánh, sân và nhân sự (AZ-008)

Khởi động HTTPS bằng `./scripts/web-start.ps1` với chứng chỉ development hiện có. Từ [Tổng quan vận hành](https://localhost:18443/ops/schedule), dùng các trang sau theo quyền của tài khoản.

| Trang | Phạm vi |
|---|---|
| [Chi nhánh](https://localhost:18443/manage/branches) | Admin toàn hệ thống. Tài khoản nhận tiền có form riêng, chỉ hiển thị số đã che. |
| [Sân cầu lông](https://localhost:18443/manage/courts) | Admin toàn hệ thống, Manager chi nhánh mình. Chi nhánh của sân được cố định khi tạo. |
| [Tài khoản](https://localhost:18443/manage/users) | Admin quản lý Manager/Staff và có quyền mở khóa tạm. Manager chỉ quản lý Staff chi nhánh mình. |

Khi tạo hoặc cấp lại mật khẩu nhân sự, Web hiển thị mật khẩu tạm một lần trong phản hồi POST `no-store`. Chuyển mật khẩu cho đúng nhân sự qua kênh riêng. Nếu mất mật khẩu tạm, cấp lại để tạo mật khẩu mới và audit. Người nhận đổi mật khẩu ở lần đăng nhập đầu. Cấp lại mật khẩu và mở khóa là hai thao tác riêng. Mở khóa tạm xóa bộ đếm và thời điểm hết khóa, đổi stamp, giữ nguyên mật khẩu và trạng thái hoạt động.

Chuyển trạng thái chi nhánh/sân giữ nguyên dữ liệu lịch sử. Thao tác tạm ngưng kiểm tra đơn mở, lịch cố định đang hoạt động và nghĩa vụ tài chính liên quan đến chi nhánh. Cấu hình tài khoản nhận theo BIN và số chuẩn hóa kiểm tra quyền sở hữu hiện tại, snapshot booking/payment và audit lịch sử. Khi có đơn PayRef đang mở, giao dịch chưa xử lý hoặc yêu cầu hoàn đang mở, hệ thống giữ cấu hình hiện có.

Với DB development đã có, chạy `./scripts/db-verify.ps1 -Action GrantAuthentication` để áp dụng thêm quyền quản trị và `./scripts/db-verify.ps1 -Action VerifyPermissions` để kiểm tra. Script cấp quyền có thể chạy lại. Runtime chỉ thêm/sửa các bảng và cột được chỉ định. `Courts.BranchId`, DDL và quyền xóa bảng nghiệp vụ nằm ngoài quyền runtime. Role và phạm vi chi nhánh được kiểm ở service.

`./scripts/test.ps1 -Mode Offline` chạy test không cần Docker. `./scripts/test.ps1 -Mode Full` chạy cả test quản trị, kiểm quyền, race, rowversion và đo phân trang 1.000 bản ghi bằng SQL Server Testcontainers cô lập.

Phép đo FR-BC-06 dùng 1.000 bản ghi khớp cho từng danh sách chi nhánh và sân, sau khi làm nóng truy vấn. Kết quả gồm thời gian của service và SQL cho năm trang 20 dòng. Độ trễ toàn trang trên trình duyệt và tải production cần phép đo riêng.

### Hồ sơ khách hàng, hạng thành viên và cấu hình (AZ-009)

| Trang | Quyền và thao tác |
|---|---|
| [Khách hàng](https://localhost:18443/ops/customers) | Admin xem mọi chi nhánh. Manager và Staff xem hồ sơ được tạo tại chi nhánh mình hoặc có booking tại đó. Tra cứu chính xác số điện thoại là biểu mẫu POST riêng có giới hạn lượt dùng. Kết quả gồm mã khách, tên đã che, hạng và trạng thái. |
| [Hồ sơ của tôi](https://localhost:18443/account/profile) | Customer xem và đổi tên hồ sơ của mình. Thêm, xác minh hoặc thay liên hệ cần nhập lại mật khẩu hoặc dùng xác thực Google mới đối với tài khoản chỉ dùng Google, sau đó nhập OTP. |
| [Hạng thành viên](https://localhost:18443/manage/tiers) | Admin quản lý hạng. Hạng gốc có ngưỡng 0 cố định. Chỉ xóa được hạng ngoài hạng gốc khi không có khách hàng tham chiếu. |
| [Cấu hình](https://localhost:18443/manage/settings) | Admin lưu đồng thời 11 tham số. Thời lượng tối thiểu cố định 60 phút. Bản đọc để hiển thị được cache tối đa 60 giây và hết hiệu lực ngay sau commit thành công. Đăng nhập sai đọc chính sách hiện hành từ SQL. |

Hồ sơ tạo tại quầy có ít nhất một liên hệ chưa xác minh. Email và điện thoại được chuẩn hóa và giữ duy nhất kể cả khi hồ sơ ngừng hoạt động. Với hồ sơ đã liên kết tài khoản, chủ tài khoản đổi liên hệ qua trang cá nhân. OTP được tiêu thụ cùng transaction cập nhật liên hệ, timestamp xác minh, audit và stamp. Sau khi thành công, chủ tài khoản đăng nhập lại.

Luồng hồ sơ dùng mã tham chiếu trong cookie được bảo vệ, ràng buộc với phiên đăng nhập đã cấp proof. Proof Google hết hạn sau 5 phút và dùng một lần để bắt đầu thao tác. Bản nháp liên hệ hết hạn sau tối đa 20 phút, kể cả khi gửi lại. Hạn dùng OTP tính riêng từ lúc phát hành thành công. Store nằm trong một tiến trình Web có giới hạn dung lượng. Khi Web restart, khách xác thực lại và quota OTP vẫn được tính từ SQL. Phiên được cấp trước khi có ràng buộc này cần đăng nhập lại để đổi liên hệ. Fake Email/SMS chỉ dùng ở Development có opt-in hoặc trong test. Tích hợp Google, Email và SMS thật cần xác minh riêng.

Reset mật khẩu kiểm OTP và đổi mật khẩu trong cùng transaction. AZ-022 có thể dùng callback transaction của OTP để ghép thay đổi liên hệ với tạo booking. Mốc đó cần tách phần kiểm và cập nhật liên hệ dùng chung khỏi luồng hồ sơ tự commit.

Hồ sơ khách lẻ được bảo vệ. Chỉ Admin ngừng hoạt động hồ sơ thông thường khi không còn booking mở hoặc nghĩa vụ hoàn tiền mở theo booking hay giao dịch ngân hàng. Thao tác vô hiệu hóa cả linked User và các phiên cũ, đồng thời giữ nguyên liên hệ duy nhất, lịch sử booking, thanh toán và điểm.

Quyền bổ sung cho `aerozone_app` nằm trong `scripts/auth-permissions.sql`. Các cột mới được cập nhật gồm `Customers.FullName`, `Customers.IsActive`, `MembershipTiers.Name`, `MinPoints`, `DiscountPercent`, `Description` và `SystemSettings.Value`. Runtime được thêm hạng và xóa hạng ở đúng bảng `MembershipTiers`. Điều kiện hạng gốc và hạng đang được sử dụng do service kiểm trong transaction, cùng FK bảo vệ tham chiếu. Chạy `./scripts/db-verify.ps1 -Action GrantAuthentication` và `./scripts/db-verify.ps1 -Action VerifyPermissions` cho development. `./scripts/test.ps1 -Mode Offline` chạy các test không cần Docker, còn `-Mode Full` chạy thêm các test nghiệp vụ và quyền runtime trên SQL Server cô lập.

### Quản lý bảng giá và bảng giá công khai (AZ-010)

Admin mở [Quản lý bảng giá](https://localhost:18443/manage/price-rules) và chọn Ngày thường hoặc Cuối tuần. Mỗi loại ngày có một bộ giá áp dụng chung cho mọi chi nhánh và sân. Thêm, sửa và xóa khung chỉ thay đổi bản nháp. Editor kiểm đủ 36 ô nửa giờ từ 06:00 đến 24:00, liệt kê từng khoảng hở hoặc chồng lấn và khóa nút lưu khi còn lỗi. Đơn giá chấp nhận số nguyên từ 0 đến 100.000.000 ₫/giờ. Khi chuyển loại ngày hoặc mở lại bảng giá hiện tại, biểu mẫu hỏi trước nếu bản nháp có chỉnh sửa.

Lưu thay thế toàn bộ bộ giá được chọn trong transaction Serializable. Bộ cũ chuyển sang inactive và giữ nguyên đơn giá cùng các khung giờ. SHA-256 của dữ liệu đã sắp xếp, gồm cả ID các dòng active, bảo vệ bản nháp khỏi ghi đè thay đổi đồng thời. Khi có conflict, editor giữ nội dung vừa nhập và yêu cầu mở lại bộ giá đã commit trước khi lưu lại. Gửi lại request với fingerprint cũ trả HTTP 409. Nếu mở phiên bản mới rồi lưu cùng giá trị, hệ thống tạo một bộ mới và ghi audit cho lần thay thế đó.

[Bảng giá công khai](https://localhost:18443/prices) dùng dữ liệu active đã commit từ SQL và mở cho mọi người. Khi một bộ thiếu coverage, trang hiển thị thông báo chưa sẵn sàng. Seeder giữ các bộ hợp lệ đã chỉnh và từ chối tự sửa bộ bị hỏng. `VerifyFixtures` dành cho seed nguyên bản, còn `Verify` dùng để kiểm dữ liệu đang hoạt động và lịch sử thay thế.

Quyền runtime bổ sung chỉ gồm `INSERT PriceRules` và `UPDATE PriceRules.IsActive`. Áp dụng bằng `./scripts/db-verify.ps1 -Action GrantAuthentication` và kiểm bằng `-Action VerifyPermissions`. `./scripts/test.ps1 -Mode Full` chạy SQL Server Testcontainers cho rollback, cạnh tranh lưu, audit, lịch sử và snapshot. Chạy `node --test tests/price-coverage.test.mjs` bằng Node 24.22.3 trong `.node-version` để đối chiếu cùng vectors của C#. CI cấu hình chạy cả hai kiểm tra.

AZ-010 quản lý và hiển thị đơn giá hiện hành. Tính giá booking, tính chiết khấu và quy tắc làm tròn thuộc AZ-011 trở đi. Milestone v0.2.0 cần owner final review và CI remote. Google, Email và SMS thật vẫn chờ xác minh. Proof store dùng một tiến trình, lưu khóa Data Protection trong SQL và mã hóa khóa còn deferred. .NET 8 chỉ dùng cho PRN212/demo cô lập.

Thao tác thay bảng giá dùng khóa Exclusive `AeroZone:Configuration:PriceRules`. Đọc nhất quán dùng Shared trên cùng tài nguyên. Khi cần cả tier, giá và settings, dùng thứ tự ordinal của helper hiện có: `AeroZone:Configuration:MembershipTiers`, `AeroZone:Configuration:PriceRules`, `AeroZone:Configuration:SystemSettings`. Lấy nhóm khóa cấu hình trước định danh/OTP, User, Branch, Customer, Court, FixedSchedule, Booking, BankTransaction, RefundRequest và BookingCodeSequence. Seeder lấy `AeroZone:Configuration:DemoSeed` trước khóa giá. Khóa thuộc transaction, chờ tối đa 3 giây mỗi lần. Khi gặp timeout hoặc deadlock, luồng quản lý giá thử lại tối đa ba lần bằng context và transaction mới. AZ-012 cần lấy khóa Shared và đọc giá trong chính transaction tạo hoặc đổi booking.

Nếu cần đọc log SQL, che giá trị local trước khi chia sẻ:

```powershell
. ./scripts/db-common.ps1
$secrets = Read-DbSecrets
docker logs --tail 80 aerozone-sql 2>&1 | ForEach-Object {
    ([string]$_).Replace($secrets.MSSQL_SA_PASSWORD, '[redacted]').Replace($secrets.AEROZONE_APP_DB_PASSWORD, '[redacted]')
}
```
### Quy tắc thời gian và tính giá đặt sân (AZ-011)

`BookingTimeRules`, `BookingOccupancyRules` và `PricingCalculator` nằm trong Application. Caller truyền thời điểm từ `IClock`, cấu hình có kiểu, lịch hiện có của sân, bộ giá đang hoạt động và chính sách giá của khách. Kết quả là `Result<T>`. Các hàm chỉ tính toán trên đầu vào.

- Giờ chơi là `DateTimeKind.Unspecified` theo giờ Việt Nam UTC+07:00, tương thích `datetime2(0)`. Giờ kết thúc của khoảng nửa mở `[Start, End)` có thể là 24:00, biểu diễn bằng 00:00 hôm sau. Ngày vận hành và loại ngày tính giá theo `Start`. Mở cửa 06:00, các mốc cách nhau 30 phút, thời lượng tối thiểu 60 phút và tối đa theo settings.
- `now` được đổi sang UTC+07:00 và cắt phần lẻ dưới giây. Quầy và hệ thống yêu cầu `Start >= now`. Online, kể cả đổi lịch, yêu cầu `Start >= now + MinOnlineLeadMinutes`. Thiếu lead trả `BKG_PAST` kèm thông báo thời gian đặt trước. Walk-in lấy `Start` bằng cách làm tròn xuống slot hiện tại, yêu cầu đang trong giờ mở cửa và `End > now`. API walk-in chỉ nhận giờ kết thúc, còn ngày chơi và giờ bắt đầu do hàm suy ra.
- Với đặt thường, kiểm kênh/cấu hình, khung giờ, căn mốc, thời lượng rồi đến quá khứ/lead. Walk-in kiểm giờ mở cửa và `End > now` trước khi dùng chung kiểm khoảng. Khoảng trong ngày có `End <= Start` trả `BKG_DURATION_MIN`. Ngoài giờ trả `BKG_OUTSIDE_HOURS` trước lỗi căn mốc. Cấu hình sai hoặc instant không biểu diễn được ở giờ Việt Nam trả `VAL_FORMAT`. `BookingInterval` có constructor riêng và các thuộc tính chỉ đọc. Khoảng walk-in giữ dấu hiệu đã được chuẩn hóa từ `now`; calculator kiểm dấu hiệu này với loại booking.
- Khi tạo hoặc đổi lịch, `BookingOccupancyRules.Validate` kiểm tính hợp lệ của dữ liệu được cung cấp, sau đó kiểm overlap trước khi xét hai khoảng trống sát đơn mới. Thiếu lịch kề thì lấy 06:00 và 24:00. Chỉ khoảng trống đúng 30 phút bị từ chối. Trên cùng sân, mọi trạng thái hợp lệ trừ `Cancelled` đều được xét, kể cả `Pending` chưa được hủy, `Completed` và `NoShow`. Khoảng sai hoặc trạng thái ngoài enum trả `VAL_FORMAT`. Caller đã xác thực quyền đổi lịch mới được truyền ID chính xác cần loại trừ. Luồng tạo luôn để trống ID loại trừ. Gap Rule chỉ áp dụng khi tạo hoặc đổi lịch.
- `PricingCalculator.Calculate` nhận khoảng đã hợp lệ, các `PriceBand` đang hoạt động và `BookingPricingPolicy` do server xác định. Validator AZ-010 kiểm toàn bộ bộ giá của loại ngày đang tính. Dữ liệu sai định dạng được trả trước lỗi phủ giá. Nếu vừa thiếu khung vừa chồng lấn, lỗi của slot sai sớm nhất theo giờ local được trả về, với mã `PRC_NOT_COVERED` hoặc `PRC_OVERLAP`. Báo giá và các block chỉ đọc, với danh sách block riêng của báo giá. `DepositPercentSnapshot` luôn giữ tỷ lệ cấu hình đầu vào, kể cả walk-in có `DepositAmount = 0`.
- Mỗi block lấy `PricePerHour / 2m` và giữ phần lẻ 0,5 ₫ theo `decimal(18,1)`. Cộng rồi làm tròn Original đến đồng, AwayFromZero. Final làm tròn tương tự sau khi áp chiết khấu lên Original đã làm tròn. Cọc lấy `min(Final, ceil(Final × tỷ lệ / 100 / 1000) × 1000)`. Walk-in có cọc 0, khách lẻ không hưởng chiết khấu và khách hội viên nhận sân walk-in vẫn có thể hưởng hạng.
- Ví dụ SRS thứ Tư 16:30–18:30 với bốn block 40.000 + 60.000 + 60.000 + 60.000 ₫, giảm 10%, cọc 30% cho kết quả 220.000 → 198.000 → 60.000 ₫. Ví dụ R2 với block 40.000,5 + 60.000 ₫ cho kết quả 100.001 → 90.001 → 28.000 ₫.

AZ-012 cần dùng cùng các hàm cho preview và mutation. Preview chỉ ước tính và chỉ đọc. Mutation kiểm quyền, lấy Shared locks theo thứ tự `AeroZone:Configuration:MembershipTiers` → `AeroZone:Configuration:PriceRules` → `AeroZone:Configuration:SystemSettings` trước các khóa authorization/resource theo DB §5. Sau khi lấy khóa cần đọc lại sân, khách, settings, tier, giá và lịch đã commit, lấy giờ mới từ `IClock`, rồi kiểm lại và lưu atomically. Cấu hình dùng Exclusive locks tương thích. Truy vấn occupancy phải lấy toàn bộ lịch chặn trên sân/ngày hoặc đủ các dòng overlap cùng hai lịch kề gần nhất. Tập chỉ có các dòng giao với ứng viên sẽ bỏ sót Gap Rule. Service lưu `Booking`, block giá và snapshot cấu hình trong transaction. Ánh xạ theo SDS §7.8 dùng HTTP 409 cho `BKG_OVERLAP` và 422 cho `VAL_*`, các lỗi thời gian, Gap Rule và `PRC_*`. Test AZ-011 xác nhận phép tính UAT-01 và Gap Rule UAT-03. Transaction, cạnh tranh BR-06, endpoint và UI cần kiểm ở các mốc triển khai tương ứng.

```powershell
dotnet restore AeroZone.sln --locked-mode
dotnet build AeroZone.sln --configuration Release --no-restore --warnaserror
./scripts/test.ps1 -Mode Offline
./scripts/test.ps1 -Mode Full
node --test tests/price-coverage.test.mjs
```

Final review AZ-011 chạy Offline 224 test và Full 264 test (124 unit, 100 integration offline, 40 SQL Server cô lập). Tất cả đều pass, Application line coverage 96,84% (368/380) và C#/Node pass 36/36 vector giá.

### Dịch vụ lịch trống và tạo đơn (AZ-012)

- `IAvailabilityService.ReadCounterAsync` và `ReadOnlineAsync` trả sân đang hoạt động và 36 slot của ngày vận hành, từ 06:00 đến 24:00. Truy vấn lấy các sân theo chi nhánh rồi lấy lịch chặn theo lô cho cả ngày. Slot trống chỉ là thông tin occupancy. Khi gửi thêm ứng viên cho một sân, kết quả kiểm thời lượng, quá khứ, lead, overlap và Gap Rule nằm riêng trong `Candidate`. Portal nhận thông tin sân và slot, không có chủ đơn, liên hệ, ghi chú hoặc dữ liệu tài chính.
- `IBookingService.PreviewCounterAsync` và `PreviewOnlineAsync` đọc bảng giá, hạng và settings dưới cùng nhóm Shared locks trong transaction chỉ đọc. Báo giá từ calculator AZ-011 là ước tính. Preview và availability không giữ sân hoặc sinh mã. Availability trả lỗi nếu phát hiện khoảng giờ chặn sai, kể cả khi chưa gửi ứng viên. Hai contract nội bộ `CreateCounterAsync` và `CreateOnlinePayAtCounterAsync` tách riêng. Online hỗ trợ lựa chọn nộp cọc tại quầy. Chưa có endpoint tạo đơn.
- Admin có phạm vi toàn hệ thống. Manager/Staff chỉ đặt trong chi nhánh của mình. Customer online được gắn với hồ sơ active theo `UserId` trong DB và có thể đặt khác chi nhánh mở hồ sơ. Service kiểm lại role, branch, SecurityStamp, trạng thái active, lockout và yêu cầu đổi mật khẩu.
- Khách ngoài phạm vi quầy cần `BookingSelectionProof` từ tra cứu exact-phone thành công và có giới hạn lượt qua AZ-009. Proof ngẫu nhiên lưu trong bộ nhớ giới hạn, gắn với phiên cookie, actor, role, branch, SecurityStamp, hồ sơ và số chuẩn hóa. Mỗi phiên có một proof hiệu lực **5 phút từ lúc cấp**. Có thể dùng lại trong thời hạn đó cho preview và tạo đơn. Preview không gia hạn. Proof mới thay proof trước, logout thu hồi và lần đăng nhập mới dùng phiên khác. Nếu thay số, thay quyền, chuyển chi nhánh, đổi stamp, restart hoặc bị loại khỏi cache thì cần tra cứu lại. Create đối chiếu số hiện tại dưới khóa Customer. Proof chỉ cho phép chọn khách để đặt sân, không cấp quyền xem chi tiết hồ sơ.
- Giao dịch tạo dùng Serializable. Service kiểm lại sân, chi nhánh và khách dưới khóa, rồi đọc cấu hình, giá, hạng và lịch chặn đã commit. Lịch chặn gồm toàn bộ ngày và bỏ Cancelled. Sau khi chờ khóa sequence, cùng một giá trị `now` từ `IClock` được chuẩn hóa đến giây cho kiểm thời gian cuối, `CreatedAt`, audit thành công và D/H. Create kiểm lại proof trước khi cấp mã.
- Mã `BKyyyyMMdd-seq:D3` dùng ngày chơi theo giờ Việt Nam. D3 là độ rộng tối thiểu. Cấp số dưới khóa `AeroZone:BookingCodeSequence:yyyyMMdd` trong cùng transaction, sau kiểm tra nghiệp vụ. Đơn, sequence, block giá và audit thành công cùng commit hoặc rollback. Lỗi từ chối được audit qua context riêng sau khi thoát transaction, với mã lỗi và không có liên hệ, OTP hoặc ghi chú.
- Đơn Single cọc dương là Pending, cọc 0 là Confirmed. Online Pending nộp cọc tại quầy có `D = min(now + DepositDeadlineHours, Start)` và `H = D`. Counter và Online Confirmed do cọc 0 để trống D/H. Hai luồng đều lưu policy snapshot đầy đủ, contact đã trim, số điện thoại chuẩn 10 chữ số nếu có, Notes tối đa 500 ký tự, và block giá revision 1 giữ nửa đồng. Số liên hệ Online có thể khác hồ sơ, chỉ được lưu trên đơn. Service không sửa hồ sơ hoặc tạo PayRef, Payment, hoàn tiền hay điểm.
- Runtime SQL được thêm INSERT cho `Bookings`, `BookingPriceDetails`, `BookingCodeSequences` và UPDATE cột `BookingCodeSequences.LastSequence`. Dùng `./scripts/db-verify.ps1 -Action GrantAuthentication`, `VerifyPermissions` và `Verify` trên Docker development. Các bài test tạo booking chạy trên SQL Server Testcontainers cô lập.

```powershell
dotnet restore AeroZone.sln --locked-mode
dotnet build AeroZone.sln --configuration Release --no-restore --warnaserror
./scripts/test.ps1 -Mode Offline
./scripts/test.ps1 -Mode Full
node --test tests/price-coverage.test.mjs
```

Final review AZ-012 pass 225 test Offline và 288 test Full (124 unit, 101 integration offline, 63 SQL Server), 0 fail và 0 skip. Application line coverage là 96,23% (383/398). Bốn ca SQL final review kiểm proof theo phiên và TTL, lịch lưu sai, preview đọc cấu hình nhất quán và biên lead sau chờ sequence lock. Ca Offline kiểm logout hủy cả proof đã cấp và lượt tra cứu chưa cấp xong của đúng phiên.

Sau khi Docker Desktop được mở lại theo ngoại lệ đã duyệt, SQL Server tự khởi động theo `unless-stopped`. `StartedAt` đổi từ `2026-12-03T02:15:10.134153603Z` thành `2026-12-04T06:48:45.678241484Z`. Container ID, volume, schema, dữ liệu và quyền giữ nguyên. Compose chỉ recreate Web. Trusted HTTPS đã được kiểm trên đúng image do Compose vừa build, với key ring và chứng chỉ cũ.

### Retry, idempotency và giới hạn Online Pending (AZ-013)

- Hai contract tạo đơn nội bộ nhận `requestKey` trước `correlationId` và `CancellationToken`. Caller tạo một khóa ổn định cho một lần gửi logic, giữ nguyên khi gửi lại sau timeout, mất phản hồi hoặc restart, và tạo khóa mới khi chủ động gửi dữ liệu khác. Khóa gồm 1–64 ký tự `a–z` hoặc `0–9`, không trim, đổi hoa/thường hay cắt chuỗi. Tập này nhất quán giữa so sánh ordinal, application lock và unique index SQL, kể cả với collation không phân biệt hoa thường hoặc quy tắc SQL về dấu cách cuối. Client .NET có thể dùng `Guid.NewGuid().ToString("N")` để sinh 32 ký tự hex viết thường, liền nhau. Service từ chối định dạng có gạch ngang. Key giúp nhận diện lần gửi logic, còn quyền đến từ phiên đăng nhập hiện tại.
- Phạm vi receipt là `U:<UserId>` từ actor xác thực, operation `CreateBooking` và request key. SHA-256 dạng hex tính từ JSON UTF-8 v1 với thứ tự thuộc tính cố định, gồm sân, ticks giờ địa phương của khoảng chơi, loại Single, kênh, CustomerId đã xác định, tên và ghi chú đã trim, phone chuẩn 10 chữ số, và PayAtCounter cho Online. Ghi chú rỗng được quy về null. Hash độc lập với giá, chính sách, giờ máy chủ, mã sinh ra, correlation, token và phiên. Receipt chỉ lưu metadata và `BookingId` trong `ResultJson` cùng transaction với sequence, đơn và các block giá. Audit thất bại có mã lỗi, không nhận metadata receipt. Replay thành công không ghi thêm audit tạo đơn.
- Thứ tự khóa thuộc transaction là Shared `MembershipTiers` → `PriceRules` → `SystemSettings`, khóa receipt theo hash của phạm vi, User, Branch (Shared), Customer, Court, rồi sequence theo ngày. Khóa chờ tối đa 3 giây. Dưới khóa receipt, truy vấn đọc dữ liệu đã commit và seek đúng phạm vi trên filtered unique index để tránh chặn key khác khi tìm một receipt chưa có. Trước khi trả receipt hay báo xung đột hash, service xác minh phiên/actor hiện tại và quyền đọc chính booking đã lưu theo chi nhánh hoặc chủ sở hữu hiện tại. Proof tra cứu xác thực việc chọn khách khi tạo mới. Replay cùng hash trả `IsReplay=true`, ID/mã, trạng thái, thời gian, D/H, tiền, revision và block giá hiện đang lưu, kể cả sau một thay đổi trạng thái đã commit. Tên sân/chi nhánh được đọc theo quan hệ hiện tại của booking. Giá và cấu hình hiện hành, hạn proof, lead và quota tạo mới không được dùng để tính lại replay.
- Các lỗi SQL được thử lại trước commit là deadlock 1205, lock timeout 1222, timeout application lock 51020 và command timeout -2. Mỗi lần thử dùng context và transaction Serializable mới, đọc lại quyền, thời gian, giá, tier, settings, occupancy và quota. Tối đa ba lần thử lại sau lần đầu, chờ 20/40/60 ms có hỗ trợ hủy. Lỗi validation, nghiệp vụ hoặc ràng buộc tất định không retry. Sau rollback, thất bại cuối được audit một lần theo khả năng ghi DB, với log cảnh báo đã lược bỏ dữ liệu nếu audit lỗi.
- Khi mất xác nhận commit hoặc gặp duplicate tại đúng filtered index receipt, service đóng transaction cũ và đọc receipt có kiểm quyền bằng context mới. Phục hồi có một lần đọc đầu và tối đa hai lần thử lại trên các mã SQL transient nêu trên, chờ 20/40 ms. Nếu không xác định được kết quả, caller giữ cùng key khi thử lại. `BKG_COMMIT_UNKNOWN` biểu thị kết quả chưa xác định.
- Dưới khóa Customer, một lượt Online cọc dương chỉ được tạo khi tổng Online Pending của chủ hồ sơ trên toàn hệ thống nhỏ hơn `MaxPendingPerCustomer` (mặc định 3, khoảng 1–20). Pending quá hạn chưa bị hủy vẫn chiếm suất. Counter/System và các trạng thái khác không chiếm suất. Online xác nhận ngay do cọc 0 và replay không dùng thêm suất. Giảm giới hạn không hủy lịch đã có.
- Khi AZ-015/AZ-022 tích hợp endpoint, giữ key trên form trong vòng đời một lần gửi logic. Ánh xạ `BKG_OVERLAP`, `BKG_CONCURRENCY`, `IDEMPOTENCY_CONFLICT` và `BKG_COMMIT_UNKNOWN` sang 409. Với commit chưa rõ, hướng dẫn gửi lại cùng key. Khi payload xung đột, kiểm tra kết quả của lần gửi ban đầu trước khi dùng key mới. Ánh xạ `BKG_PENDING_LIMIT` sang 422 và dùng quy ước 403/404 cho các lỗi quyền. AZ-013 chỉ có service nội bộ.

Chạy `./scripts/test.ps1 -Mode Full` để kiểm cả 50/1.000 yêu cầu cùng slot, cùng key, mất xác nhận commit, rollback và quota nhiều sân trên SQL Server Testcontainers. Mỗi ca đồng bộ mọi lời gọi tại lần mở context đầu tiên trong service. Sau khi đủ lời gọi vào service, SqlClient cấp kết nối qua `OpenAsync` với pool tối đa 16 kết nối. Harness đo riêng số lời gọi đã vào service, đỉnh lời gọi chưa hoàn tất và đỉnh giao dịch đang giữ kết nối SQL. Yêu cầu luân phiên giữa ba cặp actor và khách hàng để tranh khóa Court độc lập. Truy vấn SQL độc lập kiểm số cặp lịch chồng lấn. Kiểm UAT lưới/realtime, tải HTTP, cập nhật phone bằng OTP và thanh toán ngân hàng thuộc các mốc sau.

Hai ca cùng slot ghi kết quả và histogram vào TRX. Kiểm tra persistence yêu cầu 0 cặp booking chồng lấn, 1 lần cấp số, 1 receipt thành công và đúng 2 block giá. Ca khác key giữ receipt đầu tiên chưa commit và xác nhận yêu cầu thứ hai tới được khóa Court. Execution plan của truy vấn receipt được kiểm tra để xác nhận SQL Server seek trên filtered unique index.

Lượt Full final review ngày 2026-12-04 pass 307 test, gồm 79 test SQL Server, với 0 fail, 0 skip và Application line coverage 96,48% (411/426). Ca 50 đạt đỉnh 50 lời gọi trong service, hoàn tất trong 0,684 giây với 1 lần tạo và 49 lỗi `BKG_OVERLAP`. Ca 1.000 đạt đỉnh 1.000 lời gọi trong service, hoàn tất trong 13,933 giây với 1 lần tạo và 999 lỗi `BKG_OVERLAP`. Cả hai đạt đỉnh 16 giao dịch SQL đang giữ kết nối và có 0 retry. Ca Online trên 8 sân thuộc 2 chi nhánh tạo 3 Pending và trả 5 lỗi `BKG_PENDING_LIMIT`.

### Lịch sân vận hành (AZ-014)

- `/ops/schedule` dùng layout Operations. Admin chọn chi nhánh đang hoạt động. Manager/Staff thấy chi nhánh hiện tại và nhận 403 khi gọi API sang chi nhánh khác. Panel trả 403 chung nếu đơn thuộc chi nhánh ngoài quyền và 404 nếu đơn không tồn tại hoặc không còn hiển thị trong phạm vi hợp lệ. API trả 401 nếu thiếu phiên hợp lệ và 403 với Customer. Service kiểm lại người dùng, dấu phiên, vai trò, chi nhánh và trạng thái tài khoản trong SQL.
- `GET /api/schedule?branchId=1&date=2026-12-04` trả `branchId`, `date` ISO, `openMinute=360`, `closeMinute=1440`, `slotMinutes=30`, `serverNow` ISO với offset `+07:00`, `courts` và `bookings`. Các enum là chuỗi, `version` là RowVersion Base64. Các field bổ sung `deposit` và `reservedRefund` phục vụ nhãn thanh toán từ cọc snapshot và tổng khoản hoàn Pending/Approved. `final` và `paid` giữ nguyên nghĩa số tiền đã lưu. Các chênh lệch được trình bày để đọc, không dùng làm lệnh thu. Cả API và `GET /ops/bookings/{id}/panel` dùng `no-store` và lỗi JSON có `traceId`.
- Lưới có 36 hàng từ 06:00 đến 23:30 và đường biên 24:00, cuộn trong khung riêng với hàng sân và cột giờ sticky. Booking nhiều slot là một điểm dừng bàn phím. Màu và nhãn thể hiện Pending, Confirmed, CheckedIn, Completed và NoShow. Văn bản của lịch nằm trong `src/AeroZone.Web/Resources/Schedule.resx`; ngày hiển thị `dd/MM/yyyy` và tiền theo VND. Cancelled được loại khỏi occupancy. Pending đã quá hạn vẫn hiện cho đến khi trạng thái thực sự đổi. Contact lấy từ snapshot của booking. Đơn bắt đầu trước `serverNow` vẫn xem được, còn ô trống trước giờ hiện tại chỉ hiển thị. Giao diện cộng thời gian đã trôi bằng `performance.now()`; ngày Hôm nay cũng suy ra từ mốc máy chủ.
- Nút ngày, ngày chọn, Hôm nay và Tải lại dùng fetch có hủy request cũ và kiểm tra phản hồi thuộc lần yêu cầu hiện tại. Khi tab hiển thị lại, lưới lấy lại giờ từ máy chủ. Lưới xóa dữ liệu đang hiển thị khi thất bại xác thực hoặc phân quyền. Trong lưới, Tab đi vào một ô/khối, mũi tên di chuyển theo sân hoặc giờ, Enter/Space mở panel và Escape đóng rồi trả focus. Ngoài các thành phần tương tác, ←/→ đổi ngày và T về hôm nay.
- Ô trống còn hiệu lực phát sự kiện `aerozone:schedule-select` với `{ branchId, courtId, date, slotIndex, start }`. AZ-015 dùng sự kiện này để mở form đặt sân tại quầy. Sự kiện `aerozone:schedule-invalidate` gọi lại luồng tải lịch, được dùng sau khi tạo đơn trong AZ-015 và là điểm tích hợp cho realtime AZ-020.
- Chạy `./scripts/test.ps1 -Mode Full` cho các ca SQL và `node --test tests/price-coverage.test.mjs tests/schedule-grid.test.mjs` cho JavaScript. Tùy chọn local `AEROZONE_SCHEDULE_BROWSER=1` trên ca `ProjectsCommittedDayAndContactFinancialSnapshots` tạo Kestrel HTTPS tạm với certificate localhost đã trust, chạy Chrome trên SQL fixture cô lập và lưu ảnh trong `artifacts/az014-browser`. Kestrel, profile Chrome và key ring fixture được dọn sau test.

Giao dịch đọc Serializable giữ nhất quán giữa kiểm quyền, sân và dữ liệu đặt sân. Panel dùng một câu đọc đã commit để tìm ID sân và chi nhánh, rồi đọc dữ liệu chi tiết theo phạm vi được cấp quyền. Giao dịch đóng trước khi MVC ghi phản hồi. Ca `ConcurrentScheduleReadersReleaseLocksForRealBookingCreate` kiểm thử booking ghi thật đợi khóa của hai request đọc, một request bị hủy và các khóa được giải phóng khi hoàn tất. Nghĩa vụ hoàn tiền đang mở được ưu tiên trên nhãn thanh toán kể cả khi đã thu đủ, còn các số tiền hiển thị dựa trên snapshot và dữ liệu đã lưu.

Ngày 2026-12-04, Offline pass 228 test và Full pass 313 test, gồm 85 test SQL Server, với 0 fail, 0 skip và coverage Application 96,62% (429/444). API có xác thực qua MVC TestServer dùng 5 SQL command mỗi request, gồm kiểm tra phiên và quyền. Với fixture có 155 booking, 6 sân và 7 booking hiển thị, sau 5 lượt warmup, 35 request tuần tự cho p50 90,11 ms, p95 154,73 ms, max 196,86 ms và 2.124 byte JSON mỗi phản hồi. Fixture mở rộng với 14 sân và 39 booking hiển thị vẫn dùng 5 command. Các số đo áp dụng cho fixture SQL cô lập và request tuần tự. CI kiểm số command và ghi thời gian để đối chiếu.

### Đặt sân tại quầy (AZ-015)

- Chọn ô trống để mở offcanvas. `GET /ops/bookings/new?branchId=1&court=1&date=2026-12-09&slot=21` kiểm actor, sân hoạt động, chi nhánh và lựa chọn hiện tại rồi trả partial Razor. `slot` bắt đầu từ 0 lúc 06:00, `date` là ngày vận hành Việt Nam. Giờ kết thúc chọn bằng bàn phím, theo giới hạn thời lượng hiện hành. `24:00` là nửa đêm ngày kế tiếp.
- `GET /api/customers/search?q=…` tìm theo tên hoặc số điện thoại trong phạm vi AZ-009, tối đa 10 kết quả, với 2–100 ký tự và debounce 250 ms. `POST /api/customers/exact-phone` dùng tra cứu số chính xác có giới hạn, trả tên che và proof có hiệu lực 5 phút theo phiên. `POST /api/customers/quick-add` yêu cầu tên, số điện thoại và chi nhánh. Số trùng trả `CUS_PHONE_DUP` để chọn hồ sơ có sẵn trong phạm vi hoặc đi qua tra cứu số chính xác. Hồ sơ tạo nhanh có thể vẫn còn khi đặt sân thất bại.
- Tên liên hệ bắt buộc, số điện thoại liên hệ Counter có thể để trống, ghi chú tối đa 500 ký tự. Sửa liên hệ trên form chỉ thay snapshot của đơn. Form này tạo Counter Single. Luồng WalkIn thuộc AZ-019.
- `POST /api/pricing/preview` nhận `courtId,date,start,end,customerId,lookupProof?`. Preview 250 ms có hủy request cũ và chặn phản hồi lỗi thời. Giá hiển thị theo block 30 phút với số tiền lẻ, giá gốc, chiết khấu, số tiền giảm, tổng tiền và cọc. Preview là ước tính chỉ đọc. `POST /ops/bookings` nhận thêm `name,phone?,notes?,requestKey`, tính lại theo dữ liệu hiện hành, trả 201 khi tạo và 200 khi replay. Khi giá thay đổi, panel báo và hiển thị số tiền đã lưu. Cọc lớn hơn 0 tạo Pending, cọc 0 tạo Confirmed.
- Yêu cầu ghi và preview dùng antiforgery, cookie và quyền Operations. API trả 401/403 cho lỗi quyền, 404 khi không tìm thấy tài nguyên, 422 cho validation, 409 cho xung đột và 429 có `Retry-After`. Theo từng tài khoản, mở form và preview dùng chung hạn mức 90 lượt/phút. Tạo booking, tìm khách và quick-add có cửa sổ độc lập lần lượt 30, 60 và 15 lượt/phút. Tra cứu số chính xác giữ giới hạn AZ-009 theo IP và các tầng bảo vệ hiện có.
- Khi gửi, trình duyệt khóa form và giữ nguyên payload cùng khóa ngẫu nhiên 128 bit. Phản hồi thiếu hoặc không đúng dạng được coi là chưa xác định. Khi kết quả chưa rõ hoặc bị giới hạn, dùng “Kiểm tra lại cùng yêu cầu”. Khi bị từ chối chắc chắn, sửa lỗi trước khi mở lượt gửi mới. Payload và khóa chỉ tồn tại trong bộ nhớ trang. Trong lúc còn kết quả chưa xác nhận, trang yêu cầu trình duyệt cảnh báo trước khi tải lại hoặc điều hướng. Cảnh báo phụ thuộc trình duyệt. Nếu đã mất trạng thái, kiểm tra booking trên lịch trước khi tạo yêu cầu mới. Receipt SQL vẫn bền qua restart Web khi client gửi đúng khóa và payload với quyền hiện tại.
- Khi tạo hoặc replay thành công, lịch tải lại và mở panel chi tiết đã lưu. Nếu lượt tải lịch thất bại, thông báo vẫn giữ mã đơn cạnh thao tác Tải lại. Khi xung đột khung giờ, lịch tải lại và form cho chọn ô khác, giữ liên hệ và ghi chú trong phiên trang. Tab, các phím mũi tên và Escape dùng với điều khiển HTML chuẩn, có bước xác nhận bỏ dữ liệu đã sửa.
- Giá được ước tính trên cấu hình đã commit. Khâu tạo vẫn dùng Serializable và các khóa ứng dụng theo thứ tự đã duyệt. Đọc occupancy và sequence dưới khóa sân hoặc ngày tương ứng dùng khóa đọc committed để tránh khóa khoảng chỉ mục của các sân hoặc ngày trống không liên quan.

Đo tải tạo booking bằng `dotnet test tests/AeroZone.IntegrationTests --configuration Release --no-build --no-restore --filter FullyQualifiedName~CounterFixedRateHttpCreatesPreserveSqlIntegrity`. Ca này chạy pipeline HTTP trong MVC TestServer trên SQL Server cô lập, với cookie được ký để chuẩn bị phiên, xác thực SQL và antiforgery thật. Dùng 20 operator, 40 sân, 5 ngày và pool 64, 10 lượt warmup trước 200 request với lịch phát cố định 50 request/giây trong 4 giây. Mặc định lịch có sẵn 200 booking. Đặt biến môi trường `AEROZONE_LOAD_EMPTY_CALENDAR=1` để đo lịch trống. Cả hai biến thể kiểm tra số booking, giá từng block, receipt, sequence, mã đơn duy nhất, chồng lấn và ledger.

Final review local ngày 2026-12-04 pass 229 ca Offline và 319 ca Full, gồm 90 ca SQL Server, với 0 fail, 0 skip và coverage Application 96,42% (431/447). Giữ đủ 317 tên test trước review. Node pass 36 ca parity giá, 7 ca lịch và 8 ca Counter. Trong `CounterPreviewAndCreatePersistUatSnapshotsAndReplay`, POST preview dùng MVC TestServer có xác thực và SQL Server cô lập với 155 booking. Sau 5 lượt warmup, 35 lượt tuần tự dùng 8 lệnh SQL mỗi lượt, p50 50,37 ms, p95 74,79 ms và max 76,34 ms.

Đo tạo booking qua HTTP với lịch có dữ liệu đạt 200/200 thành công và 0 retry. Thông lượng tính cả thời gian chờ request cuối là 48,59/s. p50 là 108,94 ms, p95 là 206,87 ms và max là 274,24 ms. Lượt lịch trống cũng đạt 200/200 và 0 retry, với p95 237,91 ms. Năm lượt đo quote trên Chrome qua Kestrel HTTPS ở môi trường cô lập cho 318,10–378,20 ms, trung vị 346,70 ms, gồm debounce 250 ms.

### Ghi nhận cọc và check-in (AZ-016)

- Panel lịch hiển thị số tiền đã ghi, nghĩa vụ hoàn đang mở, phần còn thiếu cọc, giới hạn thu thêm và tối đa 50 Payment gần nhất. Sau khi xác nhận kết quả, panel tải lại phiên bản đơn và yêu cầu làm mới lịch của máy đang thao tác. Nếu lịch tải thất bại, thông báo vẫn giữ mã phiếu đã ghi.
- Ma trận v2.3 cho phép `Pending` xác nhận hoặc hủy, `Confirmed` check-in, hủy hoặc NoShow, `CheckedIn` hoàn tất. Chỉ đổi lịch Single mới có thể đưa `Confirmed` về `Pending` khi thiếu cọc. Thu cọc thiếu giữ `Pending`. Endpoint của AZ-016 chỉ ghi cọc và check-in. Các trạng thái terminal giữ nguyên.
- `PaidAmount` là tổng Deposit/Final trừ Refund đã thanh toán. `ReservedRefund` là nghĩa vụ hoàn đang Pending/Approved. Xác nhận cọc khi `PaidAmount - ReservedRefund >= DepositAmount`. Giới hạn thu là `max(0, FinalAmount - PaidAmount)`. Có thể ghi khoản đã nhận trước tới tổng tiền đơn bằng một Payment Deposit. Sổ lệch thì từ chối và giữ dữ liệu để đối chiếu.
- Dùng giờ Việt Nam xuống giây, đọc đồng hồ sau khi lấy khóa. Counter/System chỉ nhận cọc trước Start. Online phải thỏa `now <= DepositDeadlineAt` và `now < HoldExpiresAt`. Giữ D/H lịch sử khi xác nhận. Check-in chỉ áp dụng cho Confirmed, từ Start trừ 30 phút đến grace snapshot (bao gồm mốc grace), với End loại trừ.
- Tiền mặt để trống snapshot ngân hàng. Chuyển khoản tay chỉ dùng cho đơn thiếu PayRef và tài khoản thực nhận đã xác định thuộc chi nhánh. Nhân viên xác nhận đã đối chiếu chứng từ thật. BIN, số tài khoản chuẩn hóa và tham chiếu đã xác minh được dùng để soát trùng trên toàn bộ khoản thu BankTransfer, kể cả khác đơn, số tiền và key. Staff ghi giờ hiện tại. Manager/Admin có thể nhập thời điểm thực nhận khi có chứng từ và lý do. Audit ghi thời điểm thực nhận riêng với lúc ghi sổ. Thu tay giữ `BankTransactionId = NULL` cho đối soát D-17b sau này.
- Chép mã giao dịch đúng như trên chứng từ, giữ chữ hoa, chữ thường và các ký tự bên trong. Soát trùng giữ nguyên định danh đó sau khi bỏ khoảng trắng bao ngoài.
- `POST /ops/bookings/{id}/payments` nhận `rowVersion`, `idempotencyKey`, `amount`, `paymentMethod` và chứng từ khi áp dụng. `POST /ops/bookings/{id}/check-in` nhận `rowVersion` và `idempotencyKey`. Cookie Operations, antiforgery và phạm vi chi nhánh áp dụng ở cả hai. Giới hạn độc lập theo người thao tác là 15 lần/phút ghi cọc, 30 lần/phút check-in và 30 lần/phút tra receipt, kèm `Retry-After` khi bị giới hạn. Số tiền trong phản hồi mutation dùng chuỗi VND để giữ chính xác đủ 18 chữ số.
- RowVersion Base64 8 byte là điều kiện cho lượt ghi mới và nằm ngoài hash nghiệp vụ. Receipt theo `U:<UserId>` + operation + key được kiểm tra trước khi từ chối RowVersion cũ. Thử lại cùng yêu cầu trong trang giữ nguyên payload và key. Nếu mất xác nhận commit, dùng receipt đã lưu để tìm lại Payment. Chỉ lưu ID đơn và key ngẫu nhiên trong session storage của tab. Sau reload, mở đúng đơn và dùng `POST /ops/bookings/{id}/payments/receipt` qua nút Kiểm tra biên nhận. Chưa thấy receipt là một quan sát tại thời điểm tra cứu. Hãy đối chiếu lịch sử và chứng từ trước khi ghi thêm, đặc biệt khi đã đóng tab hoặc mất metadata.
- Tab giữ tối đa một yêu cầu cọc chưa xác nhận. Tab mở độc lập không dùng chung dấu tra cứu. Lượt tra biên nhận mới xóa lựa chọn ngừng theo dõi của lượt cũ. Chỉ dùng tính năng ngừng theo dõi sau khi đã đối chiếu thủ công và hiểu rằng kết quả không xác nhận giao dịch trước đã rollback.
- Thứ tự khóa giao dịch là receipt, cấu hình tài khoản nếu cần, User, Branch, Customer, Court và Booking. Branch Exclusive bảo vệ việc xác minh và chống ghi trùng chuyển khoản tay. Quyền runtime mở thêm `INSERT Payments` và `UPDATE Bookings` ở bốn cột `PaidAmount`, `Status`, `UpdatedAt`, `CheckedInAt`. Cộng điểm, quyết toán, hủy, hoàn, đổi lịch, worker và đối soát ngân hàng thuộc mốc sau.

Kiểm chứng local ngày 04/12/2026 đạt 293 ca Offline và 393 ca Full, gồm 100 ca SQL Server thật. Không có ca fail hoặc skip. Coverage Application đạt 96,14% (548/570) và giữ đủ 319 tên test của AZ-015. Node 24.22.3 đạt 56 ca. Chrome qua Kestrel HTTPS cô lập kiểm 1280, 820 và 390 px, thu cọc từng phần, chứng từ không hợp lệ, RowVersion cũ, mất phản hồi sau commit, cùng-key replay, tra biên nhận sau reload và check-in qua panel.

Final review đo lại preview qua TestServer và SQL Server cô lập. Ba lượt trên fixture 155 booking, mỗi lượt khởi động 5 request rồi đo 35 request tuần tự, dùng 8 lệnh SQL mỗi request. P95 là 96,05 ms trong Full và 134,80 ms, 111,56 ms trong hai lượt lặp. P95 phần thực thi lệnh tại SQL driver tương ứng 25,61 ms, 40,50 ms và 30,78 ms, đo trước khi đọc hết kết quả. Năm lượt preview Chrome gồm debounce đạt 313,50–368,40 ms. Benchmark create in-process tại 50 request/giây tạo 200/200 đơn ở cả fixture có dữ liệu và fixture trống, với p95 lần lượt 197,75 ms và 227,46 ms, không retry hoặc overlap. Hai ca tranh một slot với 50 và 1.000 request đều nhận đủ lượt và chỉ ghi một đơn.

### Quyết toán và điểm thành viên (AZ-017)

- Trong panel lịch, Staff, Manager và Admin có quyền trên chi nhánh có thể ghi khoản thực nhận cho đơn `CheckedIn`. `POST /ops/bookings/{id}/complete` tạo Payment `Final` khi số tiền dương. Thu một phần giữ `CheckedIn`. Khi số dư ròng đủ giá cuối, đơn chuyển sang `Completed` và ghi `CompletedAt` một lần. Hoàn tất đơn đã đủ tiền hoặc giá 0 bỏ trống phương thức, chứng từ và không sinh Payment.
- `PaidAmount = SUM(Deposit + Final) − SUM(Refund)`. `NetPaid = PaidAmount − SUM(RefundRequests Pending/Approved)`. Giới hạn thu thêm là `max(0, FinalAmount − PaidAmount)`. Khi hết giới hạn mà `NetPaid < FinalAmount`, panel giải thích phần đang chờ hoàn. Mọi số tiền nhập dùng số nguyên VND. Giá chốt lấy từ snapshot của đơn.
- Khách thông thường có điểm khi `Completed`, kể cả đơn loại `WalkIn`. Hồ sơ khách lẻ dùng chung (`IsWalkIn`) luôn 0 điểm và hạng gốc. Điểm mục tiêu là `floor(min(PaidAmount, FinalAmount) / 10.000)`. Khi hoàn tất lần đầu, `Award:{BookingId}` chỉ xuất hiện nếu điểm dương. Điều chỉnh ghi `Adjustment` theo hiệu giữa mục tiêu và tổng sổ điểm của đơn nếu hiệu khác 0.
- Sổ điểm, `Customers.TotalPoints`, hạng, Payment, Booking và biên nhận đổi trong cùng transaction Serializable. Hạng cao nhất đủ ngưỡng được áp dụng ngay và hạng cao đã đạt được giữ lại. Khóa Shared MembershipTiers được lấy trước khóa Customer Exclusive để hai đơn cùng khách tuần tự cập nhật điểm. Giá lịch sử giữ theo snapshot.
- `POST /ops/bookings/{id}/completed-adjustments` dành cho Manager trong chi nhánh và Admin. Khi sổ còn giới hạn thu, họ có thể ghi khoản tăng thực nhận đã đối chiếu, kèm tham chiếu và lý do. Điều chỉnh giữ `Completed`, `CheckedInAt` và `CompletedAt`. Mọi chuyển khoản tay dùng chung định danh gồm BIN, số tài khoản nhận đã chuẩn hóa và tham chiếu ngân hàng phân biệt hoa thường giữa Deposit và Final. Với PayRef, khoản chuyển đi theo đối soát. Staff ghi theo giờ hiện tại. Manager/Admin có thể nhập giờ thực nhận từ lúc tạo đơn tới hiện tại với xác nhận đối chiếu và lý do.
- Hai thao tác dùng cùng hạn mức ghi quyết toán 15 lượt mỗi phút theo tài khoản. Tra biên nhận có hạn mức riêng 30 lượt mỗi phút theo tài khoản. Mỗi mutation yêu cầu CSRF, RowVersion Base64 và khóa yêu cầu. Receipt theo actor, operation và key được xử lý trước khi báo phiên bản cũ. Replay trả dữ kiện của giao dịch đã commit cùng tóm tắt hiện tại. Sau lỗi mạng, thử lại cùng dữ liệu và khóa hoặc tra cứu theo khóa sau reload. Biên nhận hoàn tất có thể có PaymentId null. Trình duyệt chỉ lưu loại thao tác, ID đơn và khóa để khôi phục.
- Quyền SQL bổ sung cho `aerozone_app` gồm `INSERT PointTransactions`, `UPDATE Bookings.CompletedAt` và `UPDATE Customers.TotalPoints, MembershipTierId`. Dùng `./scripts/db-verify.ps1 -Action GrantAuthentication` rồi kiểm `VerifyPermissions` và `Verify`. Kiểm thử nghiệp vụ dùng SQL Server Testcontainers cô lập.

Ma trận truy vết SRS ghi các ca kiểm thử theo yêu cầu. Tích hợp ngân hàng tự động thuộc AZ-024/025.

### Hủy đơn, hoàn tiền và phiếu nội bộ

- Lịch sân có xem trước chính sách và xác nhận hủy. Đơn Pending/Confirmed chỉ hủy trước giờ bắt đầu. Đúng hoặc trước ngưỡng miễn phí đã lưu, giữ lại 0 ₫. Sau ngưỡng giữ tối đa cọc và tiền thực còn lại, lấy mức thấp hơn. Yêu cầu hoàn mới trừ các nghĩa vụ Pending/Approved đã có. `PaidAmount` đã phản ánh tiền thực hoàn.
- `/ops/refunds` hiển thị các yêu cầu theo phạm vi chi nhánh. Staff được tạo yêu cầu trên booking cho khoản theo chính sách hoặc tiền thu thừa có căn cứ. Manager/Admin xử lý yêu cầu từ giao dịch ngân hàng đã xác minh theo R4, duyệt riêng và chỉ xác nhận thực trả sau khi đối chiếu khoản đã trả ngoài ứng dụng.
- `/ops/invoices/{bookingId}` cho xem phiếu nội bộ A5 và 80 mm. Nhấn **Phát hành để in** để ghi audit, sau đó mở hộp thoại in. Lần phát hành thứ hai trở đi có nhãn **BẢN IN LẠI**. Kiểm tra máy in vật lý còn chờ.
- Quy trình hoàn là chờ duyệt → đã duyệt → đã thực trả. Manager/Admin có thể từ chối yêu cầu sai hoặc trùng trước thời điểm thực trả, kèm lý do. Nếu vẫn còn nghĩa vụ theo chính sách, giao dịch từ chối phải bảo toàn hoặc lập yêu cầu thay thế.
- Khi ghi nhận khoản đã trả trước đó, Manager/Admin nhập giờ Việt Nam theo chứng từ đã đối chiếu. Giờ thực trả phải từ lúc duyệt đến hiện tại. `PaymentTime` và `SettledAt` lưu giờ thực trả. `ResolvedAt` và audit lưu giờ ghi sổ.
- Hoàn từ booking ghi một giao dịch Refund dương và cập nhật `PaidAmount` tại thời điểm thực trả. Booking đã hoàn tất giữ nguyên trạng thái. Sổ điểm của khách thường điều chỉnh theo thực thu sau hoàn và hạng thành viên không tự hạ. Hoàn tiền vào chưa hạch toán chỉ tăng `BankTransactions.RefundedAmount`. Doanh thu booking không giảm khi chỉ tạo hoặc duyệt yêu cầu, hoặc khi hoàn khoản ngoài sổ booking.
- Khi phản hồi bị mất, mở **Kiểm tra biên nhận**. Ứng dụng lưu mã thao tác và key trong tab. Nếu chưa thấy biên nhận, đối soát chứng từ thực trả trước khi ghi lại.
- Khóa khôi phục trên giao diện chỉ dùng trong cùng tab và có thể mất khi tab đóng. Trước khi ghi thực trả từ tab khác, đối chiếu chứng từ và trạng thái hiện tại. Phạm vi duy nhất của tham chiếu là từng nguồn hoàn. Người ghi sổ phải kiểm tra chứng từ chưa được dùng cho nguồn khác.
- Quyền bổ sung của tài khoản runtime gồm thêm RefundRequests, cập nhật các cột trạng thái/duyệt/giải quyết/thực trả, hai cột hủy của Bookings và riêng `BankTransactions.RefundedAmount`. PowerShell 7 chạy `./scripts/db-verify.ps1 -Action GrantAuthentication`, `-Action VerifyPermissions` và `-Action Verify` với Docker development đã cấu hình. Đợt này giữ **InitialCreate** và schema v2.3.
- Worker hết hạn/NoShow, hủy chuỗi Fixed, đối soát ngân hàng tự động và hồ sơ lịch sử đặt sân hoàn chỉnh sẽ theo các mốc tương ứng trong ROADMAP.

Kiểm chứng AZ-018 ngày 2026-12-05. Release build qua `--warnaserror` với 0 cảnh báo, 0 lỗi. Offline qua 335 kiểm thử. Full qua 461, gồm 126 ca SQL Server, 0 fail và 0 skip. Toàn bộ 419 tên kiểm thử của AZ-017 được giữ, trong đó có 111 ca SQL. Coverage Application đạt 95,91% (704/734). Node qua 66 ca. Chrome chạy trên HTTPS tin cậy với fixture SQL riêng, ở 1280, 820 và 390 px. Bản PDF A5 có một trang và bản 80 mm có hai trang, đã kiểm tra cả ba trang và nhãn in lại. Máy in vật lý còn chờ.

Final review đo preview tại quầy p95 134,42 ms với 8 lệnh SQL. Các lượt triển khai trước đó ghi 108,04 và 144,17 ms với 8 lệnh. Lịch sân đo p95 111,83 ms với 5 lệnh SQL, kể cả số lệnh trên fixture dày. Cả hai ca tranh chấp cùng khung giờ với 50 và 1.000 yêu cầu đều chỉ ghi một booking. Tạo tại quầy ở tải chào 50 yêu cầu/giây ghi 200/200 booking cho cả fixture đã có lịch và lịch trống, p95 lần lượt 175,08 và 172,46 ms, không overlap hay retry. Chrome preview mất tối đa 409,80 ms, gồm 250 ms debounce.

NuGet audit truy cập được feed và không phát hiện dependency trực tiếp hoặc bắc cầu có lỗ hổng. Kiểm tra quyền runtime, đối soát schema/dữ liệu, EF model, Compose và HTTPS đều đạt. Bốn startup guard trả mã 2. Container, volume, thời điểm khởi động và dấu vân tay dữ liệu SQL development khớp trước/sau. Container Web được cập nhật riêng.

Kiểm chứng local ngày 05/12/2026 đạt 308 ca Offline, 418 ca Full (205 unit, 103 integration offline, 110 SQL Server), 0 fail và 0 skip. Coverage Application đạt 96,14% (622/647). Đối chiếu TRX giữ đủ 393 tên test AZ-016, gồm 100 ca SQL. Node 24.22.3 đạt 59 ca. Chrome HTTPS cô lập đạt 1280, 820 và 390 px, gồm quyết toán từng phần, +25 điểm lên Bạc, hoàn tất với PaymentId null sau mất phản hồi và điều chỉnh đã xác minh của Manager.

Hai ca tranh slot nhận đủ 50 và 1.000 yêu cầu và mỗi ca chỉ tạo một đơn. Benchmark create đạt 200/200 ở tốc độ chào tải 50 yêu cầu/giây, p95 301,04 ms trên lịch có dữ liệu và 307,65 ms trên lịch trống. Schedule p95 124,30 ms với 5 lệnh SQL. Thời gian tối đa của năm lượt cập nhật preview trong Chrome là 482,70 ms, gồm debounce 250 ms.

Preview giữ 8 lệnh SQL. P95 là 180,81 ms ở lượt sơ bộ chạy cùng Docker build và Chrome, 170,14 ms trong Full và 162,44/114,97 ms ở hai lượt riêng. Đối chứng hai lượt trên SHA AZ-016 đã nghiệm thu, cùng máy và cùng phương pháp, cho p95 191,52/171,08 ms. Gate 150 ms vẫn chưa đạt ổn định trên máy này.

#### Final review AZ-017

Ba cặp đo chạy lần lượt AZ-016 → AZ-017, AZ-017 → AZ-016 và AZ-016 → AZ-017 trên cùng máy. Mỗi lượt dùng MVC TestServer đã xác thực, SQL Server Developer cô lập, fixture 155 booking, 5 warmup, 35 request tuần tự và 8 lệnh SQL mỗi request. Phiên bản SDK, EF, SqlClient và image SQL được giữ theo baseline.

| Cặp | Phiên bản | HTTP p50 / p95 / max (ms) | Thực thi lệnh qua SQL driver p50 / p95 / max (ms) |
|---|---|---:|---:|
| 1 | AZ-016 | 126,45 / 195,86 / 208,56 | 31,98 / 55,99 / 109,68 |
| 1 | AZ-017 | 75,55 / 152,59 / 153,22 | 24,78 / 36,65 / 50,91 |
| 2 | AZ-017 | 136,16 / 177,88 / 184,70 | 36,35 / 54,12 / 61,15 |
| 2 | AZ-016 | 110,99 / 194,44 / 227,12 | 26,06 / 63,49 / 91,63 |
| 3 | AZ-016 | 133,30 / 193,69 / 224,39 | 35,75 / 53,86 / 55,53 |
| 3 | AZ-017 | 92,41 / 157,51 / 162,74 | 22,92 / 43,65 / 44,96 |

AZ-017 có p95 thấp hơn AZ-016 trong cả ba cặp. Cả sáu lượt đều vượt mục tiêu NFR-PERF-04 là 150 ms trên máy này. Rà soát theo SHA xác nhận các đường dùng trong phép đo gồm middleware, xác thực phiên, DI, factory EF, pooling, khóa, đọc giá và fixture giữ nguyên. SQL fixture của cả hai dùng `Pooling=false`. Docker báo 16 CPU và khoảng 7,60 GiB RAM. Số liệu tài nguyên tại đầu lượt chỉ ghi nhận bối cảnh, chưa xác định được nguyên nhân độ trễ. Kết quả CI tham chiếu và hiệu năng production được đánh giá riêng.

Một lượt chẩn đoán tách riêng ghi dữ liệu của 35 request trên bản sao instrumented, với 2 lần mở kết nối và 8 lệnh SQL mỗi request. HTTP p50/p95/max là 144,57/189,87/220,88 ms. Tổng thời gian mở kết nối là 75,14/99,45/102,86 ms, tổng thời gian các lệnh SQL là 38,89/48,26/51,67 ms, trong đó lệnh lấy application lock là 4,71/6,96/8,10 ms. Phần thời gian còn lại gồm MVC và các công việc ngoài hai phép đo này. Mẫu RAM trống đầu lượt dao động khoảng 0,25–2,00 GiB, có ghi nhận hoạt động của tiến trình Windows, WSL và trình duyệt. Các phép đo chưa tách được nguyên nhân ở tầng hệ điều hành, Docker, mạng hay SQL.

Final review sửa tình huống phản hồi ghi thu cũ về sau khi panel đã bị reset. UI bỏ qua phản hồi của yêu cầu cũ và giữ khóa của yêu cầu mới đang chờ đối chiếu. Ca SQL bổ sung xác nhận quyết toán chờ writer hạng thành viên và áp dụng ngưỡng đã commit. Các ca hiện có kiểm thêm tổng sổ điểm độc lập, điều chỉnh delta 0, khóa giống nhau giữa hai operation và hạn mức chung của hai endpoint ghi quyết toán.

SQL development đã có `StartedAt` là `2026-12-05T02:07:36.285579898Z` ở lần quan sát đầu của AZ-017, so với `2026-12-04T06:48:45.678241484Z` ở baseline trước đó. Final review dùng mốc đã quan sát ngày 05/12 làm mốc đối chiếu. Container, volume, schema, seed, quyền hiệu dụng và fingerprint nghiệp vụ được kiểm bằng SQL và Docker.

Final review đạt 308 ca Offline và 419 ca Full, gồm 111 ca SQL Server, với 0 fail, 0 skip và coverage Application 96,14% (622/647). TRX giữ đủ 393 tên AZ-016 và 418 tên AZ-017 trước review. Node đạt 59 ca. Chrome HTTPS đạt 1280, 820 và 390 px, kể cả tình huống phản hồi đến muộn khi yêu cầu tiếp theo đang chờ đối chiếu. Năm lượt cập nhật preview trên Chrome có max 467,30 ms gồm debounce 250 ms.

Trong Full cuối, preview p95 đạt 143,40 ms với 8 lệnh SQL và schedule p95 đạt 121,72 ms với 5 lệnh SQL. Hai ca tranh slot nhận đủ 50 và 1.000 yêu cầu, mỗi ca ghi một đơn và 0 overlap. Create đạt 200/200 ở tải chào 50 request/giây trong cả hai fixture, với p95 463,32 ms trên lịch có dữ liệu và 450,93 ms trên lịch trống. Lượt Full đạt ngưỡng preview tại thời điểm đo. Ba cặp độc lập phía trên vẫn ghi nhận biến động vượt ngưỡng tại máy local.

## Tìm sân cho khách hàng · AZ-021

Đăng nhập bằng tài khoản Customer rồi mở `/portal/search`. Chọn chi nhánh và ngày chơi theo giờ Việt Nam. Mỗi sân đang hoạt động có 36 ô từ 06:00 đến 24:00. Ô hiện trạng thái trống, đã đặt hoặc quá hạn đặt trước. Chọn ô đầu rồi ô cuối trên cùng sân bằng chuột, chạm hoặc bàn phím. Đổi sân hay ngày sẽ bỏ lựa chọn cũ.

`GET /api/availability` chỉ trả tên, mã sân, loại sân và trạng thái các ô. `POST /portal/pricing/preview` kiểm tra khoảng giờ, thời lượng, overlap và Gap Rule bằng service Online. Sau 250 ms, giao diện hiển thị giá gốc, ưu đãi thành viên, tổng và cọc VND. Khi bấm **Tiếp theo**, `POST /portal/booking/draft` kiểm tra lại quyền, lịch và giá. Nếu báo giá đã đổi, khách phải xem lại trước khi tiếp tục.

`GET /portal/booking/confirm?draft=…` hiển thị tóm tắt chỉ đọc. Đường quay lại tìm sân đọc lại lịch và giá. Bản nháp được lưu trong bộ nhớ của Web, gắn với hồ sơ khách, phiên đăng nhập và SecurityStamp. Mỗi phiên giữ một nháp mới nhất. Giới hạn toàn tiến trình là 1.024 nháp. TTL tuyệt đối mặc định 20 phút, cấu hình qua `BookingDraft:LifetimeMinutes` (1–120 phút). Đăng xuất thu hồi nháp của phiên. Khởi động lại Web làm mất các nháp. ID lạ, hết hạn hoặc của phiên khác trả 404 cho Customer đã xác thực.

Nháp không giữ sân. Bước này không cấp BookingCode, PayRef hay ghi Booking, lịch sử giá, điểm hoặc khoản thu. AZ-022 phải kiểm tra lại lịch, giá và quyền lúc xác nhận đơn thật.

Benchmark local AZ-021 dùng MVC TestServer có xác thực và SQL Server Testcontainers với 155 booking. Mỗi endpoint chạy 5 lượt warm-up và 35 lượt tuần tự. Lịch trống trả 1.942 byte và Preview trả 314 byte. Gộp kiểm tra User và Customer vào một truy vấn giảm một lệnh SQL ở cả hai endpoint.

| Lượt local | Lịch trống p50 / p95 / max (ms) | Lệnh SQL | Preview p50 / p95 / max (ms) | Lệnh SQL |
|---|---:|---:|---:|---:|
| Trước khi gộp truy vấn | 172,19 / 273,82 / 274,06 | 7 | 95,91 / 249,01 / 295,68 | 9 |
| Sau khi gộp, lượt 1 | 87,16 / 149,29 / 185,47 | 6 | 53,99 / 162,78 / 340,70 | 8 |
| Sau khi gộp, lượt 2 | 161,88 / 225,97 / 264,87 | 6 | 89,11 / 183,14 / 188,03 | 8 |
| Full 15/12/2026 | 349,07 / 593,57 / 844,96 | 6 | 178,11 / 211,25 / 223,08 | 8 |
| Đối chứng trước tối ưu bổ sung | 344,53 / 508,16 / 534,49 | 6 | 170,98 / 186,93 / 198,70 | 8 |
| Bản thử gộp truy vấn sân | 293,53 / 603,86 / 1.615,04 | 6 | 78,11 / 213,65 / 315,75 | 7 |
| Đo lại sau khi rút thay đổi khóa | 79,54 / 155,35 / 180,81 | 6 | 57,91 / 99,07 / 115,34 | 7 |
| Full sau điều tra | 129,51 / 183,27 / 212,23 | 6 | 76,39 / 105,38 / 128,72 | 7 |

Preview vượt mục tiêu p95 150 ms của NFR-PERF-04 trong các lượt ban đầu. Lượt 2 ghi p95 34,20 ms cho tổng thời gian từ khi driver gửi lệnh đến lúc nhận reader. Full ghi 49,13 ms theo cùng phép đo, Counter Preview p95 246,58 ms và Schedule p95 167,19 ms. Phép đo driver chỉ bao phủ một phần thời gian của request và chưa xác định nguyên nhân độ trễ đầu cuối. Hai fixture tải tạo đơn đều ghi 200/200 booking tại tải chào 50 yêu cầu/giây, không overlap. p95 đạt 1.403,81 ms với lịch có dữ liệu và 2.724,03 ms với lịch trống, đều vượt ngưỡng 700 ms.

Full ngày 15/12/2026 đạt 514/514 ca, gồm 174 ca SQL Server, và giữ đủ 511 tên test của AZ-020. Coverage Application đạt 96,17% (753/783); Node đạt 73/73.

Chrome với Kestrel HTTPS và SQL fixture đo 407, 473, 440 và 848 ms, gồm debounce 250 ms, khi đồng hồ bắt đầu trước lệnh gửi phím của DevTools. Lượt đo từ sự kiện chọn ô trong trang đến khi nút Tiếp theo cập nhật mất 676 ms. Chrome xác minh luồng chức năng ở 1280, 820, 390 và 360 px, gồm thao tác chạm và bàn phím, mở lại nháp và loại bỏ phản hồi giá đến muộn. Cả hai lượt 848 và 676 ms vượt ngưỡng 500 ms và được giữ trong TRX.

Lượt đối chứng bổ sung giữ nguyên fixture, ngưỡng và tải. Counter Preview p95 149,51 ms. Tạo đơn p95 3.245,59 ms với lịch có dữ liệu và 4.714,82 ms với lịch trống. Cả hai ghi 200/200 booking, không overlap và không retry. Chrome mất 1.856 ms từ khi chọn ô đến khi cập nhật, gồm 258 ms trước fetch, 1.531 ms trong fetch và 68 ms sau fetch (các phần được làm tròn).

Bản thử giảm Customer Preview từ 8 xuống 7 lệnh SQL bằng cách đọc sân cùng truy vấn User và Customer. p50 giảm trong lượt đo, còn p95 tăng và vẫn vượt 150 ms. Counter Preview p95 là 204,01 ms. Chrome ghi 631 ms, gồm 253 ms trước fetch, 333 ms trong fetch và 45 ms sau fetch.

Bản thử gộp lệnh lấy khóa tạo đơn cho p95 2.961,17 ms với lịch có dữ liệu và 5.405,50 ms với lịch trống. Cả hai ghi 200/200 booking, không overlap. Lịch trống có 12 lượt retry sau lỗi chờ khóa 51020. Thay đổi gộp khóa đã được rút lại.

Đối chứng AZ-020 từ commit `9455541b8bbf094f77d9b07f73fd3d9bebf7b4cc`, build Release và đo trên cùng máy, đạt p95 100,33 ms cho Counter Preview, 575,80 ms cho tạo đơn có dữ liệu và 1.322,61 ms cho tạo đơn lịch trống. Cả hai fixture tải ghi 200/200 booking, không overlap và không retry. Lịch trống vượt ngưỡng ngay ở bản đối chứng. Kết quả này chưa xác định nguyên nhân độ trễ của Customer Preview.

Lượt đo sau khi rút thay đổi khóa đạt Counter Preview p95 74,23 ms, Operations Schedule p95 91,44 ms và Customer Preview p95 99,07 ms. Tạo đơn có dữ liệu đạt p95 164,86 ms và lịch trống đạt 154,52 ms, mỗi fixture ghi đủ 200 booking, không overlap và không retry.

Chrome cùng lượt đo ghi 516 ms, gồm 261 ms trước fetch, 228 ms trong fetch và 27 ms sau fetch. Sau khi giao diện tái sử dụng bộ định dạng VND và chỉ cập nhật thuộc tính `aria-pressed` của những ô đổi trạng thái, Chrome đạt 474 ms với ngưỡng dưới 500 ms. Lượt này gồm 259 ms trước fetch, 210 ms trong fetch và 5 ms sau fetch.

Full sau điều tra đạt 514/514 ca với 174 ca SQL Server, giữ đủ 511 tên test AZ-020 và coverage 96,17% (753/783). Counter Preview p95 69,58 ms, Operations Schedule p95 64,85 ms và tạo đơn có dữ liệu p95 396,65 ms. Ca tạo đơn trên lịch trống đạt 154,52 ms. Cả hai fixture tải chạy 200/200 ở tải chào 50 yêu cầu/giây, không overlap và không retry. Hai ca tranh cùng khung giờ với 50 và 1.000 yêu cầu đều đạt. Các lượt đo trước vẫn cho thấy độ trễ local biến động, kể cả ở bản đối chứng AZ-020.

## PayRef, VietQR và kết quả đặt sân · AZ-023

Luồng xác nhận hỗ trợ thanh toán tại quầy và VietQR mô phỏng. Chuyển khoản tắt mặc định. Với fixture SQL cô lập ở môi trường Development, cấu hình `OnlineBankPayments__Mode=Fake` và `OnlineBankPayments__Accounts__<branchId>` bằng đúng số tài khoản fixture đã chuẩn hóa. Chi nhánh phải active, có đủ bộ BIN giả lập `000000`, số tài khoản, tên chủ tài khoản và ngân hàng, đồng thời vượt kiểm tra quyền sở hữu hiện tại và lịch sử. Các phép thử có ghi dữ liệu dùng SQL Testcontainers.

Đơn online chọn chuyển khoản và có cọc tạo PayRef từ CSPRNG (AZ + 8 ký tự, 40 bit ngẫu nhiên). Filtered unique index bảo vệ toàn bảng. Va chạm chính xác trên index đó được thử lại trong transaction mới với số lần giới hạn. PayRef, bốn trường snapshot nhận tiền, booking, giá, audit, receipt và thay đổi số điện thoại qua OTP nếu có cùng commit. Đơn không cọc vào Confirmed ngay và không có PayRef, QR hoặc Payment.

Đơn chuyển khoản Pending giữ `D=min(CreatedAt+DepositDeadlineHours,Start)` và `H=min(D+BankTransferGraceMinutes,Start)`. Quầy dùng H=D. `/portal/booking/receipt?key=...` phục hồi biên nhận sau khi mất phản hồi. `/portal/bookings/{id}` và `/portal/bookings/{id}/qr.png` kiểm tra Customer sở hữu đơn và phiên hiện tại, trả 404 với đơn của khách khác và đặt no-store. Kết quả đọc tiền đã ghi nhận, số cọc còn lại và trạng thái đã commit. QR chỉ phát hành khi còn cọc và `now <= D && now < H`. Sau D dừng lời mời thanh toán, sau H hiển thị hết hạn giữ sân.

VietQR được render bằng QRCoder `PngByteQRCode`. Payload dùng NAPAS 247, VND, cọc thực tế còn thiếu, PayRef ở 62/08 và CRC16-CCITT. Vector độc lập đã kiểm tra có CRC `651C` và `02B1`. ZXing.Net chỉ dùng trong project test, gồm giải mã PNG nhận qua HTTPS từ Docker Web Linux. Xem quyết định ngoại lệ dependency ở DECISIONS.md và cổng đánh giá lại ở AZ-028. Chrome local dùng chứng chỉ tin cậy và SQL fixture riêng.

Phạm vi hiện tại là PRN212/demo cô lập. Không chuyển tiền thật. AZ-024 xử lý webhook, xác minh provider và ghi có tự động. AZ-025 xử lý đối soát và cập nhật định kỳ. AZ-028 tiếp tục theo dõi Customer Preview. Số đo và bằng chứng nghiệm thu được ghi trong ROADMAP.md.

### Kết quả kiểm tra AZ-023 trước nghiệm thu

Full trên bản cuối có 526 test đạt, gồm 183 SQL Server thật, với 0 fail và 0 skip. Coverage Application đạt 95,82% (779/813). Node có 74 test đạt. QR đã được giải mã độc lập từ Docker Web Linux, qua HTTPS. Chrome riêng đạt 411 ms gồm debounce 250 ms. Hai lượt đã ghi nhận 517 ms và 512 ms khi kiểm cùng luồng khác.

Preview được tối ưu số lượt đọc SQL và giữ nguyên kiểm quyền, fixture, debounce và ngưỡng. Full trước tối ưu cuối có Counter Preview p95 180,66 ms với 8 lệnh SQL. Một lượt tập trung sau đó có Customer Preview p95 150,35 ms với 6 lệnh. Với bản cuối, lượt tập trung cho Customer/Counter Preview p95 118,21/133,89 ms, mỗi endpoint dùng 5 lệnh. Full bản cuối đo Customer/Counter Preview p95 167,54/94,41 ms, cũng với 5 lệnh. Customer Preview vẫn vượt ngưỡng 150 ms ở Full, nên AZ-023 chưa được nghiệm thu. Các lượt vượt ngưỡng được giữ trong TRX local. Điều tra độ trễ tương đối của Preview vẫn thuộc AZ-028.

### Đối chứng độ trễ Customer Preview

Đã chạy AZ-022 tại commit `a83c851` và AZ-023 theo thứ tự A/B, B/A, A/B. Cùng SDK, runtime, SQL image, TestServer, dữ liệu 155 booking, đăng nhập, cấu hình pooling tắt, 5 warmup và 35 request tuần tự mỗi lượt. Cả sáu lượt đầu hoàn tất không lỗi. Các cặp p95 A/B lần lượt là 162,62/220,35 ms, 182,83/121,24 ms và 209,58/187,64 ms.

Diagnostic phát hiện ba lệnh đọc được EF đánh giá đồng bộ ngoài projection của AZ-023. Cả 40 request diagnostic sinh 8 lệnh trong SQL log, trong khi bộ đếm cũ chỉ ghi 5 lệnh async. Đã đưa các phép đọc sân, giá và occupancy vào projection tương quan, khôi phục hình dạng truy vấn của đường ghi, và cập nhật interceptor đếm cả sync lẫn async. Test Preview xác nhận không có lệnh đồng bộ trong các request đo. Điều kiện actor, Customer active, scope sân, Shared app lock, giá/cấu hình hiện hành và kiểm overlap/Gap Rule giữ nguyên.

Sau sửa, ba cặp theo cùng thứ tự cho p95 A/B là 240,91/197,51 ms, 220,00/229,55 ms và 203,87/169,63 ms. AZ-022 thực chạy 8 lệnh, AZ-023 chạy 5. p95 driver ở cả ba cặp thấp hơn trên AZ-023. Sáu lượt đều có 35 request thành công. CPU, RAM khả dụng và tiến trình cạnh tranh ghi theo từng lượt trong báo cáo đo cục bộ.

Ở mẫu diagnostic chậm 222,10 ms trước sửa, đọc phiên mất 105,83 ms và mở kết nối/bắt đầu transaction Preview mất 56,74 ms, trong khi tổng thời gian driver ghi được của cùng request là 24,69 ms. Không thấy GC pause hoặc backlog ThreadPool ở mẫu này. Chi phí mở kết nối là phần cần theo dõi, với pooling tắt theo protocol hiện hành. Chưa đủ bằng chứng quy biến thiên cho một tiến trình hoặc cho môi trường. Sau sửa, plan thật trả 11 dòng ở truy vấn actor/Customer/sân/settings và 6 dòng ở truy vấn tier/giá/occupancy trên fixture. Plan dùng index seek trên phạm vi sân/ngày khi đọc occupancy. Mẫu chậm nhất của lượt diagnostic sau sửa là 403,25 ms, với khoảng 116,65 ms đọc phiên và 226,65 ms mở kết nối/bắt đầu transaction. Cùng mẫu, cấu hình dưới khóa mất 3,54 ms, materialization quote mất 3,08 ms và không thấy GC pause hay ThreadPool backlog tại mốc đo. Đây là thời gian từng pha trong cùng request. Không quy phần chênh giữa hai p95 riêng biệt cho một nguyên nhân. Theo dõi tương đối tiếp tục tại AZ-028.

Chu kỳ cuối sau sửa giữ đủ 526 test .NET, gồm 183 SQL Server và 343 Offline, với 0 fail/skip. Node đạt 74 test và coverage Application đạt 95,82% (779/813). Chrome HTTPS đạt 386 ms, gồm debounce 250 ms. Counter Preview p95 106,06 ms, Operations Schedule 78,40 ms, Create có dữ liệu 197,11 ms và Create lịch trống 197,72 ms. Hai lượt Create lưu 200/200, không trùng lịch hoặc retry. Hai ca tranh cùng lịch 50/1.000 yêu cầu mỗi ca chỉ tạo một booking.

**Customer Preview p95 trong Full là 159,71 ms với 5 lệnh SQL và vẫn vượt ngưỡng 150 ms.** Chủ dự án cho phép commit triển khai và push theo ngoại lệ local một lần dành riêng AZ-023. Cả CI triển khai và CI nghiệm thu phải đạt p95 ≤150 ms theo cùng phương pháp đo. Xem quyết định D-18/R5 trong DECISIONS.md. SQL development và các annotated tag giữ nguyên. Docker Web Linux tạo PNG và qua giải mã độc lập. Các cổng build, runtime, NuGet, Docker, EF và quyền SQL đạt.

## Xác nhận đặt sân trực tuyến · AZ-022

Từ lưới sân khách hàng, **Tiếp theo** mở `/portal/booking/confirm` với bản nháp của phiên hiện tại. Form điền sẵn tên và số hồ sơ, cho sửa liên hệ và ghi chú, rồi hiển thị giá, cọc, hạn cọc và chính sách hủy/hoàn hiện hành. Server yêu cầu xác nhận lại khi giá hoặc chính sách thay đổi. Phương thức tại mốc này là thanh toán tại quầy. Cọc dương tạo đơn Pending với D = H và hạn tối đa là giờ bắt đầu. Cọc 0 tạo đơn Confirmed. QR và kết quả thanh toán thuộc AZ-023.

- Checkbox cập nhật tài khoản mặc định tắt. Khi tắt, số chỉ được lưu trong đơn.
- Khi bật và dùng lại đúng số đã xác minh của hồ sơ, server lưu đơn với số đó và giữ nguyên hồ sơ.
- Với số mới, số chưa xác minh hoặc hồ sơ chưa có số, khách xác thực lại bằng mật khẩu hoặc Google đã liên kết đối với tài khoản chỉ dùng Google. Sau đó khách dùng SMS ChangePhone với proof gắn User, Customer, phiên, draft, số đích và SecurityStamp.

Giao dịch Serializable kiểm lại khóa sở hữu số, sân trống, lead time và giới hạn Online Pending. Booking, chi tiết giá, sequence, thay đổi số, consume OTP, SecurityStamp và receipt commit cùng nhau. Lần nhập OTP sai được đếm theo cơ chế OTP hiện có. Khi đổi số, phiên cũ mất hiệu lực và khách đăng nhập lại để xem kết quả đã commit tại `/portal/booking/receipt?key=…`. Khóa yêu cầu được cấp cùng draft. Browser lưu riêng khóa mờ trong sessionStorage để khách tra cứu trong cùng tab nếu mất phản hồi. Nếu đã có URL kết quả, khách có thể tải lại URL ngay cả khi draft đã được dọn. Bản nháp và proof tạm mất khi Web khởi động lại. Receipt đã commit vẫn được lưu. SMS tích hợp thật vẫn thuộc gate nhà cung cấp. Kiểm thử sử dụng fake sender trong fixture cô lập.

Review kiểm tra callback Google đến muộn, cô lập proof, rollback sau bốn lần ghi trong giao dịch và mất xác nhận sau commit SQL. Callback gắn với mã riêng của lần xác thực, nên kết quả của yêu cầu cũ không thể xác minh số của yêu cầu mới trên cùng draft. Trường hợp mất xác nhận sau khi đổi số vẫn khôi phục receipt đã commit và thu hồi phiên cũ.

Kiểm thử tập trung cuối đạt 5 ca SQL/MVC/OIDC và Node đạt 74 ca. Một lượt xác nhận chỉ lưu snapshot mất 531,84 ms với 25 lệnh SQL. Một lượt xác nhận có đổi số mất 303,81 ms với 35 lệnh SQL. Lượt tiêm mất xác nhận sau commit SQL mất 309,00 ms với 43 lệnh. Đây là từng mẫu qua MVC, gồm xác thực request và ghi giao dịch. Thời gian gửi hoặc nhập OTP nằm ngoài phép đo. Chrome HTTPS qua ở 1280/820/390 px với fake SMS, kể cả nhập sai mã và tra cứu sau đăng nhập lại. Gate cập nhật báo giá đạt 481 ms gồm debounce.

Full local đạt 519 ca, gồm 179 ca SQL Server với 96,00% coverage Application (769/801). Release có 0 warnings/errors. Hai ca rollback tham số hóa đã qua trong TRX. Danh sách gate được sửa để yêu cầu chính xác cả hai tên biến thể. Full đo p95 Customer Preview 106,41 ms (7 lệnh SQL), Counter Preview 94,07 ms (8 lệnh) và Operations Schedule 63,94 ms (5 lệnh). Fixture tạo đơn có dữ liệu và lịch trống lần lượt đạt p95 96,66 và 306,49 ms. Mỗi fixture ghi đủ 200 đơn, không overlap và không retry.
