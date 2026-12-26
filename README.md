# BE-PWMS-AI

PWMS-AI (Port Warehouse Management System) là web quản lý kho cảng: theo dõi hàng nhập, xuất và vị trí từng lô hàng trong kho. AI hỗ trợ lập và so sánh các phương án xếp hàng, người có quyền duyệt rồi mới áp dụng. Mặt bằng kho xem được ở dạng 2D và 3D.

Dự án đang phát triển, hiện mới có phần khung.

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
API vẫn khởi động khi chưa có database, chỉ `/health/ready` báo 503. Khi cần database, tạo database `pwms` rồi đặt mật khẩu bằng user-secrets (dùng chung cho cả hai cách chạy):
```bash
dotnet user-secrets set "ConnectionStrings:pwms" "Host=localhost;Port=5432;Database=pwms;Username=postgres;Password=<mật khẩu>" --project Pwms.Api
```
Không ghi mật khẩu vào `appsettings*.json`.

## Test
```bash
dotnet test Pwms.slnx
```

## Cấu trúc
```text
Pwms.Api/          điểm chạy duy nhất, gom mọi module thành một API
Pwms.AppHost/      Aspire, chỉ dùng khi dev
Pwms.Persistence/  kết nối, transaction chung, outbox
BuildingBlocks/    lỗi chuẩn, bảo mật web
Modules/           10 module nghiệp vụ, hiện là khung rỗng
Tests/
```
Module nào lo việc gì và quy tắc giữa chúng: [docs/systemmd/architecture.md](docs/systemmd/architecture.md). Quy tắc làm việc: [AGENTS.md](AGENTS.md).
