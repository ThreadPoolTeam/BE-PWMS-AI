# Đăng nhập, tài khoản và quản trị hệ thống

- **Người làm:** SonNPXSE183201
- **Module:** Authentication, Audit
- **PR:** #1

## Đã làm

- Dựng schema PostgreSQL và lệnh tạo quản trị viên đầu tiên.
- Thêm phiên cookie, refresh xoay vòng, CSRF, xác thực email và khôi phục mật khẩu bằng OTP.
- Thêm hồ sơ, ảnh, quản trị người dùng và vai trò, import Excel, cấu hình bảo mật có phiên bản.
- Ghi nhật ký cùng transaction, có tra cứu, thống kê ngày và xuất CSV.
- Chạy thử trên PostgreSQL 18 và Mailpit. Một lần import tạo 3 tài khoản và gửi 3 thư tạo tài khoản.
- Test hợp đồng gọi đủ 47 endpoint và mọi mã lỗi quan sát được qua HTTP. Thêm endpoint hoặc mã lỗi mà thiếu ca test thì bộ test báo đỏ.
- Thêm quy tắc cấm push thẳng hay vượt bảo vệ `dev`, `staging`, `main` và skill `git-workflow`.
- Thêm mẫu thư HTML cho thông báo tạo tài khoản, OTP xác thực email và OTP đặt lại mật khẩu. Bản chữ trơn vẫn gửi kèm.
- Thêm bộ lọc cho danh sách người dùng, vai trò, phiên đăng nhập và lịch sử cấu hình bảo mật.
- Siết quy tắc email và số điện thoại dùng chung cho API, import và `create-admin`.

## Đã chốt

- Khóa tạm khi đăng nhập chỉ chặn lần đăng nhập mới. Sai mật khẩu hiện tại 5 lần trong 15 phút thu hồi phiên đang dùng.
- Cấu hình thời hạn tuyệt đối áp dụng khi mở phiên. Hạn nhàn rỗi áp dụng khi phát hoặc xoay refresh token.
- Cookie truy cập sống bằng nửa hạn nhàn rỗi, tối đa 5 phút. Bằng nửa mà không có trần thì với mặc định 30 phút, người vừa thao tác vẫn mất phiên sau 16 phút nghỉ.
- `SYSTEM_ADMIN` không được mất quyền nào qua API, kể cả khi vai trò khác đang giữ quyền đó, vì quản trị viên chỉ cấp được quyền mình đang có.
- Bốn quyền `USER_MANAGE`, `ROLE_MANAGE`, `CONFIG_MANAGE`, `AUDIT_VIEW` là quyền quản trị. Quản trị viên tạo, sửa, khóa được tài khoản có quyền nghiệp vụ mình không có, nhưng không tự gán quyền đó cho mình.
- Đăng nhập bằng email, bỏ tên đăng nhập và mật khẩu tạm. Người dùng tự đặt mật khẩu lần đầu qua liên kết trong thư, hạn 72 giờ.
- Quản trị viên không cấp lại mật khẩu. Người dùng quên mật khẩu tự khôi phục bằng OTP.
- Đăng xuất không cần còn phiên, luôn trả 204 và xóa cookie.
- CSV xuất tối đa 10.000 dòng. Ngày thống kê theo múi giờ Việt Nam.

## Còn lại

- Vai trò nghiệp vụ như `AUTHORIZED_MANAGER` chưa có quyền nào. Module thêm quyền nghiệp vụ cần chốt ai được gắn quyền đó vào vai trò, vì API chỉ cho gắn quyền mình đang có.
- Frontend nối luồng refresh, đặt mật khẩu lần đầu, xác thực email, OTP đặt lại mật khẩu và trạng thái import theo README.
