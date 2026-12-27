# Đăng nhập, tài khoản và quản trị hệ thống

- **Người làm:** SonNPXSE183201
- **Module:** Authentication, Audit
- **PR:** chưa có

## Đã làm

- Dựng schema PostgreSQL và lệnh tạo quản trị viên đầu tiên.
- Thêm phiên cookie, refresh xoay vòng, CSRF, xác thực email và khôi phục mật khẩu bằng OTP.
- Thêm hồ sơ, ảnh, quản trị người dùng và vai trò, import Excel, cấu hình bảo mật có phiên bản.
- Ghi nhật ký cùng transaction, có tra cứu, thống kê ngày và xuất CSV.
- Chạy thử trên PostgreSQL 18 và Mailpit. Một lần import tạo 3 tài khoản và gửi 3 thư mời.
- Test hợp đồng gọi đủ 48 endpoint và mọi mã lỗi quan sát được qua HTTP. Thêm endpoint hoặc mã lỗi mà thiếu ca test thì bộ test báo đỏ.
- Thêm quy tắc cấm push thẳng hay vượt bảo vệ `dev`, `staging`, `main` và skill `git-workflow`.
- Thêm mẫu thư HTML cho thông tin đăng nhập, OTP xác thực email và OTP đặt lại mật khẩu. Bản chữ trơn vẫn gửi kèm.
- Siết quy tắc email và số điện thoại dùng chung cho API, import và `create-admin`.

## Đã chốt

- Khóa tạm khi đăng nhập chỉ chặn lần đăng nhập mới. Sai mật khẩu hiện tại 5 lần trong 15 phút thu hồi phiên đang dùng.
- Cấu hình thời hạn tuyệt đối áp dụng khi mở phiên. Hạn nhàn rỗi áp dụng khi phát hoặc xoay refresh token.
- Mật khẩu tạm do quản trị viên cấp luôn phải kèm OTP qua email, vì quản trị viên biết mật khẩu đó.
- Đăng xuất không cần còn phiên, luôn trả 204 và xóa cookie.
- CSV xuất tối đa 10.000 dòng. Ngày thống kê theo múi giờ Việt Nam.

## Còn lại

- Frontend nối luồng refresh, xác thực email, OTP đặt lại mật khẩu và trạng thái import theo README.
