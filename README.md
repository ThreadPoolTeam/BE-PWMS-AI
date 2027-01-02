# BE-PWMS-AI

PWMS-AI (Port Warehouse Management System) là web quản lý kho cảng: theo dõi hàng nhập, xuất và vị trí từng lô hàng trong kho. AI hỗ trợ lập và so sánh các phương án xếp hàng, người có quyền duyệt rồi mới áp dụng. Mặt bằng kho xem được ở dạng 2D và 3D.

Backend đã có đăng nhập, hồ sơ cá nhân, quản trị tài khoản và vai trò, cấu hình bảo mật và nhật ký.

| Repo | Vai trò |
|---|---|
| [FE-PWMS-AI](https://github.com/ThreadPoolTeam/FE-PWMS-AI) | Giao diện web: React, Vite, TypeScript, Ant Design |
| BE-PWMS-AI (repo này) | API và database: .NET 10, PostgreSQL 18 |

Backend là modular monolith, mỗi module theo Clean Architecture.

## Cần cài
- .NET 10 SDK
- PostgreSQL 18

Aspire và các package khác tự tải khi build.

## Chạy
```bash
dotnet dev-certs https --trust       # một lần, cho HTTPS localhost
dotnet run --project Pwms.Api        # chỉ API
dotnet run --project Pwms.AppHost    # qua Aspire, có dashboard
```
Chọn một trong hai lệnh `run`, không chạy cùng lúc vì trùng port.

| Địa chỉ | Nội dung |
|---|---|
| https://localhost:7080/scalar | Tài liệu API (chỉ ở Development) |
| https://localhost:7080/health/live | API đang chạy |
| https://localhost:7080/health/ready | API nối được PostgreSQL |
| https://localhost:17080 | Aspire dashboard, mở bằng link `login?t=...` in ra terminal |

## Nối PostgreSQL
Khi dev, mặc định dùng PostgreSQL trong Docker, chỉ dùng Neon khi cần. Quy tắc ở `docs/systemmd/database.md`. Lệnh sau tạo sẵn database `pwms`, lần sau chỉ cần `docker start pwms-postgres`:
```powershell
docker run -d --name pwms-postgres -e POSTGRES_DB=pwms -e POSTGRES_PASSWORD=<mật khẩu> -p 127.0.0.1:5432:5432 -v pwms-postgres-data:/var/lib/postgresql postgres:18
```

API vẫn khởi động khi chưa có database, chỉ `/health/ready` báo 503. Khi cần database, tạo database `pwms` (lệnh Docker trên đã tạo sẵn) rồi đặt mật khẩu bằng user-secrets (dùng chung cho cả hai cách chạy):
```bash
dotnet user-secrets set "ConnectionStrings:pwms" "Host=localhost;Port=5432;Database=pwms;Username=postgres;Password=<mật khẩu>" --project Pwms.Api
```
Không ghi mật khẩu vào `appsettings*.json`.

### Dựng schema PostgreSQL 18

Chạy từ thư mục gốc của repo sau khi tạo database `pwms`. Các script được áp vào database trống theo thứ tự tên tệp. `psql` hỏi mật khẩu hoặc dùng thông tin từ cấu hình máy của bạn.

```powershell
Get-ChildItem docs/database-schema -Recurse -Filter *.sql |
  Sort-Object Name |
  ForEach-Object {
    psql -h localhost -U postgres -d pwms -v ON_ERROR_STOP=1 -f $_.FullName
    if ($LASTEXITCODE -ne 0) { throw "Không áp dụng được $($_.Name)" }
  }
```

Khi triển khai, dùng tài khoản tạo schema riêng. Tài khoản API chỉ cần quyền làm việc với dữ liệu, gồm `INSERT` và `SELECT` trên hai bảng chỉ ghi thêm là nhật ký và lịch sử cấu hình.

### Cập nhật Neon `production` bằng CI

Khi một PR được merge vào `dev` và test qua, CI chạy `scripts/apply-schema.sh` lên nhánh Neon `production`. Script chỉ chạy file SQL chưa có trong bảng `public.schema_history`, bảng trước, dữ liệu mẫu sau. Một file lỗi thì hoàn tác tất cả. File có `DROP`, `TRUNCATE` hoặc `DELETE FROM` phải chờ người duyệt.

Người có quyền Admin cài đặt một lần **trước khi merge** phần CI này:

1. Ghi nhận các file đã chạy tay trên `production`, dùng chuỗi kết nối trực tiếp (không có `-pooler`):
   ```bash
   DATABASE_URL='<chuỗi kết nối>' bash scripts/apply-schema.sh --baseline <các file đã chạy>
   ```
2. Trong Settings > Environments, tạo `neon-production` và `neon-production-destructive`. Cả hai chỉ cho nhánh `dev` dùng và có secret `DATABASE_URL` là chuỗi trên. Riêng `neon-production-destructive` bật **Required reviewers**.
3. Tạo nhãn `sql-fix`. Sau khi merge, tạo ruleset riêng cho `dev` với check bắt buộc `sql-files`. Không thêm vào ruleset chung của `main`, `staging` và `dev`, vì check này chỉ chạy cho PR vào `dev`, PR lên `staging` sẽ không merge được.

CI không cập nhật nhánh `dev-<tên>`. `neon branches reset dev-<tên> --parent` làm mới nhánh từ `production` và **xóa dữ liệu riêng** trên nhánh đó.

### Tạo quản trị viên đầu tiên

```powershell
dotnet run --project Pwms.Api -- create-admin
```

Nhập email, mã nhân viên, họ tên, bộ phận và mật khẩu hai lần. Lệnh từ chối nếu đã có quản trị viên. Tài khoản này được xác thực email sẵn và đăng nhập được ngay.

### Bảo vệ đăng nhập

Ngoài Development, API không khởi động nếu thiếu một trong hai giá trị đầu hoặc tắt đăng nhập 2 bước.

| Cấu hình | Nội dung |
|---|---|
| `Security:TurnstileSecretKey` | Secret key của Cloudflare Turnstile. Ở Development để trống thì bỏ qua bước này |
| `Security:DataProtectionKeysPath` | Thư mục cố định giữ khóa mã hóa. Cần sao lưu và chỉ tài khoản chạy API đọc được. Mất thư mục này thì mọi ứng dụng xác thực đã cài không dùng được nữa |
| `Security:TwoStepLogin` | Mặc định bật. `appsettings.Development.json` tắt sẵn để dev cho nhanh, đặt `true` để thử |

Quản trị viên cuối cùng mất cả điện thoại và mã khôi phục thì chạy lệnh sau trên máy chủ, nhập email và lý do:

```powershell
dotnet run --project Pwms.Api -- reset-two-step
```

### SMTP cho môi trường dev

Mailpit nhận thư kiểm thử trên SMTP `1025` và có hộp thư web ở `http://localhost:8025`.

```powershell
docker run --rm --name pwms-mailpit -p 127.0.0.1:1025:1025 -p 127.0.0.1:8025:8025 axllent/mailpit
```

Mở terminal khác và cấu hình SMTP riêng cho tiến trình API dev. Giá trị một dấu cách tắt xác thực SMTP cho cấu hình Mailpit.

```powershell
$env:Smtp__Host = '127.0.0.1'
$env:Smtp__Port = '1025'
$env:Smtp__From = 'pwms@example.test'
$env:Smtp__Username = ' '
$env:Smtp__Password = ' '
$env:Smtp__LoginUrl = 'http://localhost:5173/login'
$env:Smtp__AllowPlaintext = 'true'
dotnet run --project Pwms.Api
```

Để gửi thư thật, dùng [Resend](https://resend.com/docs/send-with-smtp). Xác thực tên miền gửi và tạo API key trên Resend, rồi mở một terminal mới để dùng các giá trị user-secrets. Tên đăng nhập luôn là `resend`, mật khẩu là API key. Địa chỉ gửi phải thuộc tên miền đã xác thực. Cổng `587` dùng STARTTLS, cổng `465` dùng TLS ngay khi kết nối.

```powershell
dotnet user-secrets set "Smtp:Host" "smtp.resend.com" --project Pwms.Api
dotnet user-secrets set "Smtp:Port" "587" --project Pwms.Api
dotnet user-secrets set "Smtp:From" "2TY <no-reply@tên-miền-đã-xác-thực>" --project Pwms.Api
dotnet user-secrets set "Smtp:Username" "resend" --project Pwms.Api
dotnet user-secrets set "Smtp:Password" "<API key của Resend>" --project Pwms.Api
dotnet user-secrets set "Smtp:LoginUrl" "http://localhost:5173/login" --project Pwms.Api
dotnet user-secrets set "Smtp:AllowPlaintext" "false" --project Pwms.Api
```

`Smtp:LoginUrl` chỉ được dùng `http` với localhost ở môi trường dev, nơi khác phải là HTTPS.

API vẫn khởi động khi chưa cấu hình SMTP và ghi trạng thái tạm dừng gửi thư vào log.

SMTP dev và database của test phải dùng cấu hình riêng. SMTP có thể nhận thư trước khi API kịp lưu trạng thái gửi. Sau lỗi không xác định được kết quả, lần thử lại có thể gửi thêm thư. Dùng thông tin trong thư mới nhất. Yêu cầu OTP chưa gửi hết hạn sau 15 phút. Tác vụ dọn xóa địa chỉ email lúc kết thúc hoặc hết hạn và xóa dữ liệu dùng đếm tần suất sau một giờ, kể cả khi SMTP chưa sẵn sàng. Khi chạy sau proxy, đặt `Security:TrustedProxies` thành danh sách địa chỉ IP hoặc dải CIDR (ví dụ `10.0.0.0/8`) của proxy tin cậy. Thiếu cấu hình này thì mọi người dùng bị tính chung một IP. Hiện giới hạn đăng nhập, OTP và import dùng cho một tiến trình API. Trước khi triển khai nhiều tiến trình, chuyển kiểm soát tần suất ra gateway tin cậy hoặc kho đếm dùng chung. Các tiến trình cũng cần kho khóa Data Protection dùng chung, bền vững và được mã hóa để duy trì cookie, CSRF và OTP.

### Tích hợp frontend

- Gọi API từ cùng origin HTTPS. Trong dev, proxy `/api` sang API HTTPS ở `https://localhost:7080` bằng `API_PROXY_TARGET` và dùng chứng chỉ dev tin cậy ở proxy. Nếu proxy kết thúc TLS rồi gọi API qua HTTP, proxy cần chuyển đúng `X-Forwarded-Proto` và địa chỉ đó phải nằm trong `Security:TrustedProxies`.
- Giữ `credentials: 'same-origin'`. Gọi `resetCsrfToken()` sau đăng nhập và đăng xuất, trước khi gọi refresh sau lỗi `401`, và sau khi refresh thành công. Dùng cookie do trình duyệt quản lý.
- Khi endpoint cần phiên trả `401`, lấy CSRF token mới và gọi `POST /auth/refresh` một lần dùng chung cho các yêu cầu đang chờ trong tab. Sau khi refresh thành công, lấy CSRF token mới rồi gửi lại yêu cầu ban đầu một lần. Khi gặp `409 REFRESH_ALREADY_ROTATED`, chờ tab khác cập nhật cookie rồi thử yêu cầu ban đầu. Nếu refresh trả `401`, chuyển về đăng nhập.
- Đăng nhập bằng `email`, `password` và `turnstileToken`. Khi gặp `403 MFA_REQUIRED`, mở bước nhập mã theo `method`: `EMAIL`, `APP` hoặc `APP_SETUP`. Chi tiết ở `docs/systemmd/api.md`. Khi gặp `LOGIN_STEP_INVALID`, quay lại bước nhập mật khẩu. Nếu `emailConfirmed` là `false`, dùng `POST /auth/email-verification/send` và `POST /auth/email-verification/confirm` trước khi mở các màn khác.
- Trang ở `Smtp:LoginUrl` đọc `#activation=<token>`, xóa phần này khỏi thanh địa chỉ rồi hiện màn đặt mật khẩu lần đầu. Gửi token làm `resetToken` cùng `newPassword`, `confirmPassword` tới `POST /auth/reset-password`, sau đó cho đăng nhập. Khi gặp `INVALID_RESET_TOKEN`, báo liên kết hết hạn và hướng dẫn nhờ quản trị viên gửi lại thư.
- Quên mật khẩu có ba bước `POST /auth/forgot-password`, `POST /auth/forgot-password/verify-otp`, và `POST /auth/reset-password`. FE giữ `resetToken` trong bộ nhớ của luồng đặt lại cho đến khi gửi `resetToken`, `newPassword`, `confirmPassword`.
- Khi lưu số điện thoại qua PUT /profile, gửi kèm version vừa đọc. Nếu nhận 409 VERSION_CONFLICT, tải lại hồ sơ trước khi lưu.
- Tạo người dùng trả hồ sơ. Trường `isActivated` cho biết người dùng đã đặt mật khẩu lần đầu hay chưa. Mẫu thư nằm ở `Modules/Authentication/Infrastructure/MailTemplates`. Import nhận tệp mẫu `.xlsx` và mặc định chỉ xem trước. Tạo thật với `dryRun=false` và theo dõi qua `GET /users/imports/{id}`.

## Test

Test tích hợp cần Docker để chạy PostgreSQL 18 riêng với các script schema trên.
```bash
dotnet test Pwms.slnx
```

## Cấu trúc
```text
Pwms.Api/          điểm chạy duy nhất, gom mọi module thành một API
Pwms.AppHost/      Aspire, chỉ dùng khi dev
Pwms.Persistence/  kết nối, transaction chung, outbox
BuildingBlocks/    lỗi chuẩn, bảo mật web
Modules/           các module nghiệp vụ và hợp đồng liên module
Tests/
```
Module nào lo việc gì và quy tắc giữa chúng: [docs/systemmd/architecture.md](docs/systemmd/architecture.md). Quy tắc làm việc: [AGENTS.md](AGENTS.md).
