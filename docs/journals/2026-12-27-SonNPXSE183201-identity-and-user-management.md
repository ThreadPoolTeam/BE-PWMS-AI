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

## Đã chốt

- Khóa tạm khi đăng nhập chỉ chặn lần đăng nhập mới. Sai mật khẩu hiện tại 5 lần trong 15 phút thu hồi phiên đang dùng.
- Cấu hình thời hạn tuyệt đối áp dụng khi mở phiên. Hạn nhàn rỗi áp dụng khi phát hoặc xoay refresh token.
- CSV xuất tối đa 10.000 dòng. Ngày thống kê theo múi giờ Việt Nam.

## Còn lại

- Frontend nối luồng refresh, xác thực email, OTP đặt lại mật khẩu và trạng thái import theo README.
