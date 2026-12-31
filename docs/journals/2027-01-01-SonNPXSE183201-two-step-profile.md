# Tự quản lý thiết bị đã nhớ và mã khôi phục

- **Người làm:** SonNPXSE183201
- **Module:** Authentication
- **PR:** chưa mở, nhánh `feat/two-step-profile`, làm tiếp từ `feat/login-protection`

## Đã làm

- `GET /auth/two-step` cho biết cách đăng nhập bước 2, số mã khôi phục còn lại và các thiết bị đã nhớ.
- Quên một hoặc mọi thiết bị đã nhớ. Bảng `iam.trusted_devices` lưu thêm trình duyệt để người dùng nhận ra máy của mình.
- Quản trị viên tạo lại 10 mã khôi phục bằng mã trong ứng dụng xác thực, có thư báo và nhật ký.

## Đã chốt

- Quên thiết bị không ngắt phiên đang mở, vì đã có mục thiết bị đang đăng nhập để làm việc đó.
- Tạo lại mã không nhận mã khôi phục, để người nhặt được một mã cũ không đổi được cả bộ.
- Số lần nhập sai nằm ở `iam.authenticator_apps`, tách khỏi số lần đăng nhập sai, để người mượn máy đang mở không khóa được tài khoản.

## Còn lại

- Thiết bị nhớ trước khi có file SQL này không có tên trình duyệt.
