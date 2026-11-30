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

```powershell
docker ps --filter name=aerozone-sql
docker volume inspect aerozone-sql-data --format '{{.Name}} {{.Driver}}'
```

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

`ApplyMigration` dùng `sa` cho bootstrap local, kiểm danh tính engine và lịch sử database trước khi apply. Script cấp login runtime `aerozone_app` quyền đọc ở AZ-004. Runtime đọc `ConnectionStrings:Default`. CLI đọc `ConnectionStrings:Maintenance`, chạy rồi thoát. Script cấu hình các biến môi trường theo từng thao tác rồi khôi phục giá trị cũ. `Seed` gọi `--seed-only` trong Development với `AeroZone__Database__AllowDemoSeed=true`. Ứng dụng Web không tự migrate khi khởi động.

`VerifyPermissions` kết nối bằng `aerozone_app` để kiểm role, quyền quản trị và quyền trên từng bảng. Các mốc nghiệp vụ sau sẽ cấp quyền ghi theo từng thao tác cần thiết. Quyền ghi vào EF migration history, Data Protection keys và OTP challenges cần được xem xét riêng trước khi cấp.

`Verify` gọi `--verify` chỉ đọc, kiểm schema và toàn vẹn chung. `VerifyFixtures` gọi `--verify --fixtures` để kiểm số lượng và giá trị mẫu trên database vừa seed. Chạy `Verify` nếu dữ liệu đã được sử dụng hoặc chỉnh sửa. Hai lệnh kiểm tra trả mã khác 0 khi phát hiện lỗi.

Muốn khởi động Web với tài khoản runtime, có thể nạp biến chỉ trong phiên PowerShell hiện tại:

```powershell
. ./scripts/db-common.ps1
$secrets = Read-DbSecrets
$env:ConnectionStrings__Default = New-DbConnectionString AeroZoneDb aerozone_app $secrets.AEROZONE_APP_DB_PASSWORD
dotnet run --project src/AeroZone.Web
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
docker build --platform linux/amd64 --tag aerozone-web:local .
./scripts/web-start.ps1
# Nếu 8080 đã được sử dụng:
./scripts/web-start.ps1 -Port 18080
```

`web-start.ps1` kiểm tra cổng và tài nguyên SQL, validate Compose ở chế độ quiet, rồi khởi động riêng Web. Compose dùng lại SQL development và volume, với đích nội bộ `sql,1433` và tài khoản read-only `aerozone_app`. Môi trường nghiệm thu dùng `http://127.0.0.1:18080/` vì cổng mặc định 8080 đang bận. Đây là HTTP loopback cho PRN212/demo cô lập. AZ-006 cần HTTPS cho cookie authentication và Google OAuth. .NET 8 chỉ dùng cho PRN212/demo và không được triển khai thương mại.

- `/health/live` trả 200 khi tiến trình Web hoạt động.
- `/health/ready` trả 200 khi truy vấn SQL thành công bằng runtime account, hoặc 503 nếu không sẵn sàng.
- Nếu Web chưa healthy, kiểm tra SQL bằng `./scripts/db-verify.ps1 -Action VerifyPermissions` và trạng thái bằng `docker ps --filter name=aerozone`.

Dừng riêng Web bằng `docker stop aerozone-web-1`. Dùng `./scripts/db-stop.ps1` nếu cần dừng SQL. Cả hai thao tác giữ volume và dữ liệu.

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

Nếu cần đọc log SQL, che giá trị local trước khi chia sẻ:

```powershell
. ./scripts/db-common.ps1
$secrets = Read-DbSecrets
docker logs --tail 80 aerozone-sql 2>&1 | ForEach-Object {
    ([string]$_).Replace($secrets.MSSQL_SA_PASSWORD, '[redacted]').Replace($secrets.AEROZONE_APP_DB_PASSWORD, '[redacted]')
}
```
