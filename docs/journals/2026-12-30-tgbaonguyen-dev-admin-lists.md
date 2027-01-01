# Sắp xếp, tìm không dấu và số liệu cho trang quản trị

- **Người làm:** tgbaonguyen-dev
- **Module:** Authentication, Audit
- **PR:** #5

## Đã làm

- Danh sách tài khoản, vai trò, lịch sử cấu hình và nhật ký nhận thêm `sort`. Bỏ trống thì thứ tự như cũ.
- Tìm theo tên, bộ phận và lý do không cần gõ dấu.
- `GET /users/summary` đếm tài khoản theo trạng thái, nhận cùng điều kiện tìm với danh sách.
- `GET /roles` trả thêm `memberCount`, và 5 người đầu trong `members` nếu người gọi có quyền `USER_MANAGE`.
- Lọc được nhiều giá trị một lần: `roleId`, `departments`, `permissionId`, `actorId`, `action`, `targetType`. Giá trị chứa ký tự điều khiển thì báo 422.
- `GET /users/departments` trả các bộ phận đang có và số người, để làm danh sách chọn.
- `GET /audit-events/daily` trả số sự kiện từng ngày theo giờ Việt Nam, bỏ trống là 7 ngày gần nhất.
- `GET /auth/password-policy` trả độ dài mật khẩu tối thiểu, không cần đăng nhập.

## Đã chốt

- Không đổi cấu trúc bảng, vì nhóm chưa làm ERD. Tìm không dấu dùng biểu thức chính quy thay vì extension `unaccent`. Khi dữ liệu lớn thì thêm cột đã bỏ dấu và index, chỉ cần sửa `SearchPattern` cùng nơi gọi.
- Cột được sắp xếp khai báo trong validator của từng danh sách. Thêm cột mới thì sửa validator và hàm `Sorted`.
- `action` và `targetType` gửi cùng lúc tính là một điều kiện, chỉ cần khớp một trong hai.
- Người giữ vai trò chỉ có trong danh sách, không có trong chi tiết, để không bị ghi vào nhật ký thay đổi.
- Người chỉ có quyền `ROLE_MANAGE` không thấy tên người giữ vai trò, chỉ thấy số lượng. Khi đó API bỏ hẳn trường `members`; mảng rỗng nghĩa là chưa ai giữ.
