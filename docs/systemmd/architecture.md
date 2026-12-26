# Kiến trúc

Modular monolith: một API, một database, nhiều module. Chỉ `Pwms.Api` chạy; nó gom controller của mọi module.

## Module

| Module | Sở hữu |
|---|---|
| Authentication | Tài khoản, vai trò, phân kho |
| MasterData | Khách hàng, loại hàng |
| Layout | Mặt bằng, ô kho |
| Contracts | Hợp đồng, hạn mức, giữ ô |
| Inventory | Nhập, xuất, di dời, kiểm kê |
| Placement | Tính phương án xếp hàng, duyệt phương án |
| Reporting | Báo cáo, dữ liệu 2D/3D. Chỉ đọc |
| AiAssistant | Trợ lý AI. Không tự ghi dữ liệu nghiệp vụ |
| Audit | Nhật ký thao tác |
| Notifications | Thông báo |

Chức năng thuộc module sở hữu dữ liệu mà nó thay đổi.

## Layer trong module

Mỗi module là một project có bốn thư mục:

| Layer | Chứa | Không được dùng |
|---|---|---|
| `Domain` | Entity, quy tắc nghiệp vụ | Layer khác, EF Core, ASP.NET Core |
| `Application` | `Features/<UseCase>/`, interface | `Infrastructure`, `Presentation`, EF Core |
| `Infrastructure` | `DbContext`, configuration, repository, service | `Presentation` |
| `Presentation` | Controller | |

Mỗi use case là một thư mục trong `Features/`, chứa request, validator, handler và response của nó. Không có thư mục `DTOs/` hay `Validators/` chung.

Ngoại lệ: `User` và `Role` trong `Authentication` được kế thừa kiểu của ASP.NET Core Identity.

## Gọi module khác

- Chỉ qua interface trong project `Modules/<Module>.Abstractions`. Tạo project này khi có module đầu tiên cần gọi.
- Không đọc bảng, `DbContext` hay entity của module khác.
- Hai module không gọi vòng lại nhau.
- Module có nút bấm mở transaction rồi gọi module khác. Ví dụ duyệt phương án: `Placement` đổi trạng thái, gọi `Contracts` giữ ô, gọi `Audit` ghi nhật ký. Lỗi bước nào thì hủy tất cả.

`Pwms.Architecture.Tests` kiểm chiều phụ thuộc giữa các layer và tham chiếu giữa các module. Không kiểm gọi vòng.
