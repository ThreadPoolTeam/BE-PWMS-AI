# API

- Route bắt đầu bằng `/api/v1/`, danh từ số nhiều, kebab-case.
- Controller chỉ nhận request, gọi handler và trả kết quả. Không chứa nghiệp vụ, không trả entity ra ngoài.
- Validate bằng FluentValidation trong thư mục use case.
- Quyền kiểm ở backend cho mọi endpoint, gồm cả phạm vi kho của người dùng.
- Mọi endpoint hiện trong Scalar với `ProducesResponseType` cho kết quả và lỗi. Không viết XML comment trên controller.

## Đăng nhập và bảo mật

- Dùng cookie phiên, không dùng JWT. Request ghi dữ liệu phải có header `X-CSRF-TOKEN`.
- Lấy người dùng từ phiên, không nhận `userId` của người thao tác từ request.
- Đăng nhập sai luôn trả cùng một lỗi, không cho biết tài khoản có tồn tại hay không.
- Không trả chi tiết exception ra ngoài.

## Mã trả về

| Trường hợp | Mã |
|---|---|
| Đọc, sửa thành công | 200 |
| Tạo mới | 201 |
| Không có nội dung trả về | 204 |
| Chưa đăng nhập, thiếu quyền | 401, 403 |
| Không tìm thấy | 404 |
| Xung đột dữ liệu, ví dụ ô đã có người giữ | 409 |
| Dữ liệu nhập sai | 422 |

Lỗi theo RFC 9457, luôn có `code` và `traceId`. Lỗi nghiệp vụ ném `AppException` với `code` cố định, vì frontend dựa vào `code`, không dựa vào câu chữ.

Đổi hoặc bỏ field, route, `code` đang dùng thì báo người làm frontend trước.

Danh sách có phân trang trả `{ items, totalCount, page, pageSize }`.
