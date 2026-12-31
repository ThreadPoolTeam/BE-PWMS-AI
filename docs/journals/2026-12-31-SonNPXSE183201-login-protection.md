# Bảo vệ đăng nhập và đăng nhập 2 bước

- **Người làm:** SonNPXSE183201
- **Module:** Authentication
- **PR:** chưa mở, nhánh `feat/login-protection`, làm tiếp từ PR #7

## Đã làm

- Đăng nhập 2 bước: người không có quyền quản trị nhập mã trong thư, quản trị viên dùng ứng dụng xác thực kèm 10 mã khôi phục. Có API và lệnh `reset-two-step` khi mất điện thoại.
- Chống dò mật khẩu: Turnstile, giới hạn số lần sai theo IP, khóa cả email không tồn tại, chặn mật khẩu phổ biến, mã đặt lại mật khẩu 8 ký tự.
- Báo rõ tài khoản bị khóa và đã ngưng. Gửi thư cho chủ tài khoản và quản trị viên khi có việc liên quan đến bảo mật. Các ngưỡng chỉnh được trong cấu hình bảo mật, trường nào không gửi thì giữ giá trị đang dùng.
- `Security:TrustedProxies` nhận dải CIDR.

## Đã chốt

- Tài khoản bị khóa trả cùng một lỗi dù mật khẩu đúng hay sai, để người dò không biết mình đã đoán trúng.
- Mã đăng nhập nằm ở bảng riêng `iam.login_challenges`, vì sửa ràng buộc của `iam.email_otps` cần lệnh `DROP`.
- Cloudflare gặp sự cố thì bỏ qua Turnstile và giảm giới hạn theo IP, thay vì chặn mọi người.
- Mỗi lần thay đổi quyền quản trị, cấu hình hoặc xác thực 2 bước gửi một thư riêng, để kẻ chiếm được tài khoản không giấu được việc đã làm.

## Còn lại

- Phải merge cùng PR `feat/login-protection` của FE: FE cũ chỉ nhận mã 6 số và chưa có màn đăng nhập 2 bước. `appsettings.Development.json` tắt đăng nhập 2 bước để dev cho nhanh.
- Chưa có API xem và xóa thiết bị đã nhớ, tạo lại mã khôi phục.
- Trước khi triển khai cần có secret key của Turnstile và thư mục giữ khóa Data Protection, xem `README.md`.
- Số lần gọi API theo phút vẫn đếm trong một tiến trình.
