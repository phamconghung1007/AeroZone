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

`db-start.ps1` kiểm tra Docker context local, quyền sở hữu tài nguyên và cổng trước khi chạy. Lần đầu, script tạo hai mật khẩu ngẫu nhiên trong `.env` đã được Git bỏ qua. `.env.example` chỉ mô tả tên biến. Giữ `.env` cùng môi trường local để mở lại dữ liệu đang có.

Container `aerozone-sql` chạy SQL Server 2022 Developer từ `mcr.microsoft.com/mssql/server:2022-latest`, chỉ publish `127.0.0.1:14330`. Dữ liệu nằm trong Docker volume `aerozone-sql-data` tại `/var/opt/mssql`. Script in trạng thái health và digest thực tế. Floating tag phục vụ development. Dùng digest đã kiểm chứng để pin image khi thiết lập CI.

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

## Kiểm thử và dừng container

```powershell
./scripts/db-verify.ps1 -Action SqlTests   # chỉ test SQL Server thật
./scripts/db-verify.ps1 -Action AllTests   # toàn bộ solution cùng SQL Server thật
./scripts/db-stop.ps1
```

Nhóm SQL Server tạo database tên `AeroZoneDb_Test_<unique>` trên đúng engine Docker và chỉ dọn database tạm do test tạo. Khi chạy `dotnet test` trực tiếp không có cấu hình SQL test, nhóm này hiện rõ trạng thái skipped. `db-stop.ps1` giữ volume và dữ liệu. Tránh `docker compose down -v` cho môi trường này.

Nếu cần đọc log SQL, che giá trị local trước khi chia sẻ:

```powershell
. ./scripts/db-common.ps1
$secrets = Read-DbSecrets
docker logs --tail 80 aerozone-sql 2>&1 | ForEach-Object {
    ([string]$_).Replace($secrets.MSSQL_SA_PASSWORD, '[redacted]').Replace($secrets.AEROZONE_APP_DB_PASSWORD, '[redacted]')
}
```
